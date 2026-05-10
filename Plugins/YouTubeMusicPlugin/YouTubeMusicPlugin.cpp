// ─────────────────────────────────────────────────────────────────────────────
//  YouTubeMusicPlugin.cpp  –  NexVoice server plugin
//
//  Plays YouTube audio into a designated voice channel.
//
//  Requirements (must be on PATH):
//    • yt-dlp   https://github.com/yt-dlp/yt-dlp
//    • ffmpeg   https://ffmpeg.org
//
//  Config  (server working dir: plugins/YouTubeMusicPlugin/music_plugin.cfg):
//    channel_id=5          # voice channel to play into
//    volume=80             # 0–100 (default 80)
//    announce_channel=3    # text channel for "Now playing" messages (0 = same as channel_id)
//    loop=true             # loop playlist when finished (default true)
//
//  Playlist  (plugins/YouTubeMusicPlugin/youtube.txt):
//    # One YouTube URL per line. Lines starting with # are comments.
//    https://www.youtube.com/watch?v=dQw4w9WgXcQ
//    https://youtu.be/...
//
//  Chat commands (any channel):
//    !music play            start / resume
//    !music stop            stop and clear buffer
//    !music skip            skip to next track
//    !music queue           show current playlist
//    !music np              show currently playing track
//    !music volume <0-100>  change volume
//    !music reload          reload youtube.txt from disk
// ─────────────────────────────────────────────────────────────────────────────
#include "../../SDK/include/nexvoice_plugin.h"

#include <string>
#include <vector>
#include <deque>
#include <array>
#include <thread>
#include <mutex>
#include <atomic>
#include <fstream>
#include <sstream>
#include <algorithm>
#include <cstdio>
#include <cstring>
#include <cstdlib>
#include <cassert>

#ifdef _WIN32
#  define POPEN  _popen
#  define PCLOSE _pclose
#  define DEV_NULL "nul"
#else
#  define POPEN  popen
#  define PCLOSE pclose
#  define DEV_NULL "/dev/null"
#endif

// ── API table (filled by server on init) ─────────────────────────────────────
NXP_DEFINE_API();

// ── Metadata ──────────────────────────────────────────────────────────────────
static const NXP_PluginInfo s_info = {
    "YouTubeMusicPlugin",
    "1.0.0",
    "NexVoice",
    "Streams YouTube audio into a voice channel via yt-dlp + ffmpeg"
};
extern "C" NXP_EXPORT const NXP_PluginInfo* nxp_plugin_info() { return &s_info; }

// ── Constants ─────────────────────────────────────────────────────────────────
static constexpr int FRAME_SAMPLES    = 960;        // 20 ms @ 48 kHz mono
static constexpr int MAX_BUFFER_FRAMES = 250;       // ~5 s look-ahead
static const std::string PLUGIN_DIR   = "plugins/YouTubeMusicPlugin";

// ── Global state ──────────────────────────────────────────────────────────────
static NXP_Context*             s_ctx            = nullptr;
static uint16_t                 s_channel_id     = 0;
static uint16_t                 s_announce_ch    = 0;   // 0 → same as channel_id
static int                      s_volume         = 80;
static bool                     s_loop           = true;
static std::atomic<bool>        s_playing        { false };
static std::atomic<bool>        s_skip_requested { false };
static std::atomic<bool>        s_shutdown       { false };
static std::atomic<bool>        s_producer_done  { true };
static int                      s_timer_handle   = -1;

static std::vector<std::string> s_playlist;
static int                      s_playlist_idx   = -1;
static std::string              s_current_title;

using Frame = std::array<int16_t, FRAME_SAMPLES>;
static std::deque<Frame>        s_pcm_buffer;
static std::mutex               s_buf_mutex;
static std::thread              s_producer_thread;

// Playback clock: tracks when the next PCM frame should be injected.
// Reset every time playback starts so late timer ticks catch up correctly.
static std::chrono::steady_clock::time_point s_next_frame_time;
static bool                     s_clock_initialized = false;

// ── Helpers ───────────────────────────────────────────────────────────────────
static std::string trim(const std::string& s)
{
    size_t a = s.find_first_not_of(" \t\r\n");
    if (a == std::string::npos) return {};
    size_t b = s.find_last_not_of(" \t\r\n");
    return s.substr(a, b - a + 1);
}

static void announce(const char* text)
{
    if (!s_ctx) return;
    uint16_t ch = (s_announce_ch != 0) ? s_announce_ch : s_channel_id;
    if (ch != 0) nxp_send_message(s_ctx, ch, text);
}

// ── Config / playlist loading ─────────────────────────────────────────────────
static void load_config()
{
    std::ifstream f(PLUGIN_DIR + "/music_plugin.cfg");
    if (!f) return;
    std::string line;
    while (std::getline(f, line)) {
        line = trim(line);
        if (line.empty() || line[0] == '#') continue;
        auto eq = line.find('=');
        if (eq == std::string::npos) continue;
        std::string key = trim(line.substr(0, eq));
        std::string val = trim(line.substr(eq + 1));
        if      (key == "channel_id")      s_channel_id  = (uint16_t)std::stoul(val);
        else if (key == "volume")          s_volume      = std::clamp(std::stoi(val), 0, 100);
        else if (key == "announce_channel")s_announce_ch = (uint16_t)std::stoul(val);
        else if (key == "loop")            s_loop        = (val == "true" || val == "1");
    }
}

static void load_playlist()
{
    s_playlist.clear();
    std::ifstream f(PLUGIN_DIR + "/youtube.txt");
    if (!f) {
        if (s_ctx) NXP_LOG_WARN(s_ctx, "[MusicBot] youtube.txt not found");
        return;
    }
    std::string line;
    while (std::getline(f, line)) {
        line = trim(line);
        if (!line.empty() && line[0] != '#')
            s_playlist.push_back(line);
    }
    char buf[128];
    snprintf(buf, sizeof(buf), "[MusicBot] Loaded %d tracks", (int)s_playlist.size());
    if (s_ctx) NXP_LOG_INFO(s_ctx, buf);
}

// ── yt-dlp: resolve YouTube URL → direct stream URL + title ──────────────────
static bool resolve_url(const std::string& youtube_url,
                         std::string& out_stream_url,
                         std::string& out_title)
{
    // Get stream URL
    {
        std::string cmd = "yt-dlp --get-url -f bestaudio/best --no-playlist \""
                        + youtube_url + "\" 2>" DEV_NULL;
        FILE* p = POPEN(cmd.c_str(), "r");
        if (!p) return false;
        char buf[4096] = {};
        fgets(buf, sizeof(buf), p);
        PCLOSE(p);
        out_stream_url = trim(std::string(buf));
    }
    if (out_stream_url.empty()) return false;

    // Get title (best-effort)
    {
        std::string cmd = "yt-dlp --get-title --no-playlist \""
                        + youtube_url + "\" 2>" DEV_NULL;
        FILE* p = POPEN(cmd.c_str(), "r");
        if (p) {
            char buf[512] = {};
            fgets(buf, sizeof(buf), p);
            PCLOSE(p);
            out_title = trim(std::string(buf));
        }
    }
    if (out_title.empty()) out_title = youtube_url;
    return true;
}

// ── Producer thread: ffmpeg → PCM frames → s_pcm_buffer ──────────────────────
static void producer_proc(std::string stream_url)
{
    std::string cmd =
        "ffmpeg -y -loglevel quiet "
        "-reconnect 1 -reconnect_streamed 1 -reconnect_delay_max 3 "
        "-i \"" + stream_url + "\" "
        "-f s16le -ar 48000 -ac 1 -";

    FILE* pipe = POPEN(cmd.c_str(), "rb");
    if (!pipe) {
        NXP_LOG_ERROR(s_ctx, "[MusicBot] ffmpeg failed to start");
        s_producer_done.store(true);
        return;
    }

    Frame frame;
    while (!s_skip_requested.load() && !s_shutdown.load()) {
        size_t n = fread(frame.data(), sizeof(int16_t), FRAME_SAMPLES, pipe);
        if (n == 0) break;
        if (n < (size_t)FRAME_SAMPLES)
            std::fill(frame.begin() + (int)n, frame.end(), int16_t(0));

        // Apply volume scaling
        if (s_volume != 100) {
            float scale = s_volume / 100.0f;
            for (auto& sample : frame)
                sample = (int16_t)std::clamp((float)sample * scale, -32768.0f, 32767.0f);
        }

        // Back-pressure: wait if consumer is lagging
        while (!s_skip_requested.load() && !s_shutdown.load()) {
            {
                std::lock_guard<std::mutex> lk(s_buf_mutex);
                if ((int)s_pcm_buffer.size() < MAX_BUFFER_FRAMES) {
                    s_pcm_buffer.push_back(frame);
                    break;
                }
            }
            std::this_thread::sleep_for(std::chrono::milliseconds(5));
        }
    }

    PCLOSE(pipe);
    s_producer_done.store(true);
}

// ── Playback control ──────────────────────────────────────────────────────────
static void stop_producer()
{
    s_skip_requested.store(true);
    if (s_producer_thread.joinable())
        s_producer_thread.join();
    s_skip_requested.store(false);

    std::lock_guard<std::mutex> lk(s_buf_mutex);
    s_pcm_buffer.clear();
    s_clock_initialized = false; // next start_track resets the playback clock
}

static void start_track(int idx);

static void play_next()
{
    if (s_playlist.empty()) {
        s_playing.store(false);
        announce("🎵 Queue finished. Add more URLs to youtube.txt and use !music reload.");
        return;
    }

    int next = s_playlist_idx + 1;
    if (next >= (int)s_playlist.size()) {
        if (!s_loop) {
            s_playing.store(false);
            announce("🎵 Playlist finished.");
            return;
        }
        next = 0;
    }
    start_track(next);
}

static void start_track(int idx)
{
    if (idx < 0 || idx >= (int)s_playlist.size()) { play_next(); return; }

    stop_producer();
    s_playlist_idx   = idx;
    s_producer_done.store(false);
    const std::string url = s_playlist[idx];

    s_producer_thread = std::thread([url]() {
        std::string stream_url, title;
        if (!resolve_url(url, stream_url, title)) {
            NXP_LOG_WARN(s_ctx, ("[MusicBot] Could not resolve: " + url).c_str());
            s_producer_done.store(true);
            return;
        }
        s_current_title = title;
        char buf[600];
        snprintf(buf, sizeof(buf), "🎵 Now playing: **%s**", title.c_str());
        announce(buf);

        producer_proc(stream_url);
    });
}

// ── Timer tick: drain frames at wall-clock rate (20 ms / frame) ──────────────
// The clock is anchored to the moment the FIRST frame is sent, not to when
// !music play was typed. This prevents a "speed-burst" caused by debt that
// accumulates while yt-dlp is resolving the stream URL.
static void timer_tick(NXP_Context* ctx, void*)
{
    if (!s_playing.load() || s_channel_id == 0) return;

    auto now = std::chrono::steady_clock::now();

    if (!s_clock_initialized) {
        // Wait until a frame is actually available before starting the clock.
        bool have_frame;
        {
            std::lock_guard<std::mutex> lk(s_buf_mutex);
            have_frame = !s_pcm_buffer.empty();
        }
        if (!have_frame) {
            if (s_producer_done.load()) play_next();
            return; // still buffering — nothing to do yet
        }
        // Anchor clock to now: zero debt, clean start.
        s_next_frame_time   = now;
        s_clock_initialized = true;
    }

    // Send every frame that is past-due. Normally 1; after a legitimately late
    // tick it may be 2. Cap at 2 to bound recovery without audible bursting.
    static constexpr int MAX_CATCHUP = 2;
    int sent = 0;

    while (sent < MAX_CATCHUP && s_next_frame_time <= now) {
        Frame frame;
        {
            std::lock_guard<std::mutex> lk(s_buf_mutex);
            if (s_pcm_buffer.empty()) break;
            frame = s_pcm_buffer.front();
            s_pcm_buffer.pop_front();
        }
        nxp_inject_voice(ctx, s_channel_id, frame.data(), FRAME_SAMPLES);
        s_next_frame_time += std::chrono::milliseconds(20);
        ++sent;
    }

    if (sent == 0 && s_producer_done.load()) {
        s_clock_initialized = false;
        play_next();
    }
}

// ── Chat command handler ──────────────────────────────────────────────────────
static std::string build_queue_list()
{
    if (s_playlist.empty()) return "Queue is empty. Add URLs to youtube.txt.";
    std::string out = "🎵 Playlist (" + std::to_string(s_playlist.size()) + " tracks):\n";
    for (int i = 0; i < (int)s_playlist.size(); ++i) {
        out += (i == s_playlist_idx ? "▶ " : "  ");
        out += std::to_string(i + 1) + ". " + s_playlist[i] + "\n";
    }
    return out;
}

// ── Entry points ──────────────────────────────────────────────────────────────
extern "C" NXP_EXPORT NXP_Result nxp_plugin_init(NXP_Context* ctx, const NXP_HostAPI* api)
{
    NXP_INIT_API(api);
    s_ctx = ctx;
    load_config();
    load_playlist();

    if (s_channel_id == 0)
        NXP_LOG_WARN(ctx, "[MusicBot] channel_id not set in music_plugin.cfg — commands will work but playback needs a channel.");
    else {
        char buf[128];
        snprintf(buf, sizeof(buf), "[MusicBot] Ready. Music channel: %d, %d tracks loaded.", s_channel_id, (int)s_playlist.size());
        NXP_LOG_INFO(ctx, buf);
    }

    // 20 ms interval — paces one PCM frame per tick
    s_timer_handle = nxp_set_interval(ctx, 20, timer_tick, nullptr);
    return NXP_OK;
}

extern "C" NXP_EXPORT void nxp_plugin_shutdown(NXP_Context* ctx)
{
    s_shutdown.store(true);
    s_playing.store(false);

    if (s_timer_handle != -1) {
        nxp_clear_timer(ctx, s_timer_handle);
        s_timer_handle = -1;
    }

    stop_producer();
    NXP_LOG_INFO(ctx, "[MusicBot] Shutdown complete.");
}

extern "C" NXP_EXPORT NXP_Result nxp_on_chat_message(NXP_Context* ctx, const NXP_ChatMessage* msg)
{
    const std::string text = trim(std::string(msg->text));
    if (text.rfind("!music", 0) != 0) return NXP_OK;

    // Only admins/moderators can control the bot
    NXP_User user{};
    if (nxp_get_user(ctx, msg->clientId, &user) == NXP_OK) {
        std::string role(user.role);
        if (role != "admin" && role != "owner" && role != "moderator") {
            nxp_send_message(ctx, msg->channelId, "❌ Only moderators and admins can control the music bot.");
            return NXP_OK;
        }
    }

    std::string sub = trim(text.length() > 6 ? text.substr(6) : "");

    if (sub == "play") {
        if (s_channel_id == 0) {
            nxp_send_message(ctx, msg->channelId, "❌ Set channel_id in music_plugin.cfg first.");
            return NXP_OK;
        }
        if (s_playing.load()) {
            nxp_send_message(ctx, msg->channelId, "▶ Already playing.");
            return NXP_OK;
        }
        if (s_playlist.empty()) {
            nxp_send_message(ctx, msg->channelId, "❌ Playlist is empty. Add URLs to youtube.txt and use !music reload.");
            return NXP_OK;
        }
        s_playing.store(true);
        int start = (s_playlist_idx < 0) ? 0 : s_playlist_idx;
        start_track(start);
    }
    else if (sub == "stop") {
        s_playing.store(false);
        stop_producer();
        s_playlist_idx = -1;
        s_current_title.clear();
        announce("⏹ Music stopped.");
    }
    else if (sub == "skip") {
        if (!s_playing.load()) {
            nxp_send_message(ctx, msg->channelId, "❌ Nothing is playing.");
            return NXP_OK;
        }
        announce("⏭ Skipping...");
        stop_producer();
        s_producer_done.store(true); // trigger timer_tick → play_next
    }
    else if (sub == "queue") {
        nxp_send_message(ctx, msg->channelId, build_queue_list().c_str());
    }
    else if (sub == "np") {
        if (!s_playing.load() || s_current_title.empty()) {
            nxp_send_message(ctx, msg->channelId, "ℹ Nothing is currently playing.");
        } else {
            std::string m = "🎵 Now playing: **" + s_current_title + "**";
            nxp_send_message(ctx, msg->channelId, m.c_str());
        }
    }
    else if (sub.rfind("volume ", 0) == 0) {
        try {
            int vol = std::clamp(std::stoi(sub.substr(7)), 0, 100);
            s_volume = vol;
            char buf[64];
            snprintf(buf, sizeof(buf), "🔊 Volume set to %d%%", vol);
            nxp_send_message(ctx, msg->channelId, buf);
        } catch (...) {
            nxp_send_message(ctx, msg->channelId, "❌ Usage: !music volume <0-100>");
        }
    }
    else if (sub == "reload") {
        bool was_playing = s_playing.load();
        if (was_playing) {
            s_playing.store(false);
            stop_producer();
        }
        load_playlist();
        s_playlist_idx = -1;
        s_current_title.clear();
        char buf[128];
        snprintf(buf, sizeof(buf), "🔄 Playlist reloaded: %d tracks. Use !music play to start.", (int)s_playlist.size());
        nxp_send_message(ctx, msg->channelId, buf);
    }
    else {
        nxp_send_message(ctx, msg->channelId,
            "🎵 Music commands: play · stop · skip · queue · np · volume <0-100> · reload");
    }

    return NXP_OK;
}
