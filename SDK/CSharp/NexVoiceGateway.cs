// ─────────────────────────────────────────────────────────────────────────────
//  NexVoiceGateway.cs  –  WebSocket gateway connection with heartbeat, resume,
//                          reconnect, and full event dispatch
// ─────────────────────────────────────────────────────────────────────────────
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using NexVoice.Bot.SDK.Events;
using NexVoice.Bot.SDK.Models;

namespace NexVoice.Bot.SDK;

// ── Gateway opcodes (mirrors Discord gateway opcodes) ──────────────────────────
internal enum GatewayOpcode
{
    Dispatch        = 0,   // Server → Bot: event
    Heartbeat       = 1,   // Bot → Server
    Identify        = 2,   // Bot → Server: auth
    PresenceUpdate  = 3,   // Bot → Server
    VoiceStateUpdate= 4,   // Bot → Server
    Resume          = 6,   // Bot → Server: resume after disconnect
    Reconnect       = 7,   // Server → Bot: please reconnect
    InvalidSession  = 9,   // Server → Bot: session invalid
    Hello           = 10,  // Server → Bot: heartbeat interval
    HeartbeatAck    = 11,  // Server → Bot: heartbeat acknowledged
}

internal sealed class GatewayPayload
{
    public GatewayOpcode  Op { get; set; }
    public JsonNode?      D  { get; set; }  // data
    public int?           S  { get; set; }  // sequence number
    public string?        T  { get; set; }  // event name
}

public sealed class NexVoiceGateway : IAsyncDisposable
{
    // ── Events ─────────────────────────────────────────────────────────────────
    public event Func<MessageCreateEvent,    Task>? MessageCreate;
    public event Func<MessageDeleteEvent,    Task>? MessageDelete;
    public event Func<ChannelCreateEvent,    Task>? ChannelCreate;
    public event Func<ChannelDeleteEvent,    Task>? ChannelDelete;
    public event Func<ChannelUpdateEvent,    Task>? ChannelUpdate;
    public event Func<UserJoinEvent,         Task>? UserJoin;
    public event Func<UserLeaveEvent,        Task>? UserLeave;
    public event Func<UserUpdateEvent,       Task>? UserUpdate;
    public event Func<VoiceJoinEvent,        Task>? VoiceJoin;
    public event Func<VoiceLeaveEvent,       Task>? VoiceLeave;
    public event Func<VoiceMoveEvent,        Task>? VoiceMove;
    public event Func<VoiceStateUpdateEvent, Task>? VoiceStateUpdate;
    public event Func<RoleUpdateEvent,       Task>? RoleUpdate;
    public event Func<TypingStartEvent,      Task>? TypingStart;
    public event Func<TypingStopEvent,       Task>? TypingStop;
    public event Func<StreamStartEvent,      Task>? StreamStart;
    public event Func<StreamStopEvent,       Task>? StreamStop;
    public event Func<ServerReadyEvent,      Task>? Ready;
    public event Func<InteractionCreateEvent,Task>? InteractionCreate;
    public event Func<DirectMessageEvent,    Task>? DirectMessage;
    public event Func<Exception,             Task>? Error;
    public event Func<Task>?                        Disconnected;
    public event Func<Task>?                        Reconnected;

    // ── State ──────────────────────────────────────────────────────────────────
    public bool     IsConnected   { get; private set; }
    public string   SessionId     { get; private set; } = "";
    public NexUser? BotUser       { get; private set; }

    private readonly string              _token;
    private readonly string              _gatewayUrl;
    private readonly HashSet<string>     _intents;
    private ClientWebSocket?             _ws;
    private CancellationTokenSource      _cts = new();
    private int                          _seq;
    private int                          _heartbeatInterval = 30_000;
    private Timer?                       _heartbeatTimer;
    private bool                         _heartbeatAcked = true;
    private readonly SemaphoreSlim       _sendLock = new(1, 1);

    private static readonly JsonSerializerOptions _json = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = false,
    };

    public NexVoiceGateway(string token, string gatewayUrl, IEnumerable<string>? intents = null)
    {
        _token      = token;
        _gatewayUrl = gatewayUrl.Replace("http://", "ws://").Replace("https://", "wss://");
        if (!_gatewayUrl.EndsWith("/gateway")) _gatewayUrl = _gatewayUrl.TrimEnd('/') + "/gateway";
        _intents    = new HashSet<string>(intents ?? ["ALL"], StringComparer.OrdinalIgnoreCase);
    }

    // ── Connect / Disconnect ────────────────────────────────────────────────────
    public async Task ConnectAsync(CancellationToken ct = default)
    {
        _cts    = CancellationTokenSource.CreateLinkedTokenSource(ct);
        _ws     = new ClientWebSocket();
        _ws.Options.SetRequestHeader("Authorization", $"Bot {_token}");

        await _ws.ConnectAsync(new Uri(_gatewayUrl), _cts.Token);
        _ = Task.Run(() => ReceiveLoopAsync(_cts.Token), _cts.Token);
    }

    public async Task DisconnectAsync()
    {
        _heartbeatTimer?.Dispose();
        _cts.Cancel();
        if (_ws?.State == WebSocketState.Open)
            await _ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "Bot disconnect", CancellationToken.None);
        IsConnected = false;
    }

    // ── Send helpers ────────────────────────────────────────────────────────────
    private async Task SendAsync(GatewayPayload payload, CancellationToken ct = default)
    {
        if (_ws?.State != WebSocketState.Open) return;
        var json  = JsonSerializer.Serialize(new { op = (int)payload.Op, d = payload.D }, _json);
        var bytes = Encoding.UTF8.GetBytes(json);
        await _sendLock.WaitAsync(ct);
        try { await _ws.SendAsync(bytes, WebSocketMessageType.Text, true, ct); }
        finally { _sendLock.Release(); }
    }

    // ── Receive loop ────────────────────────────────────────────────────────────
    private async Task ReceiveLoopAsync(CancellationToken ct)
    {
        var buf = new byte[65536];
        var sb  = new StringBuilder();

        while (!ct.IsCancellationRequested)
        {
            try
            {
                WebSocketReceiveResult result;
                sb.Clear();
                do
                {
                    result = await _ws!.ReceiveAsync(buf, ct);
                    if (result.MessageType == WebSocketMessageType.Close) goto disconnected;
                    sb.Append(Encoding.UTF8.GetString(buf, 0, result.Count));
                }
                while (!result.EndOfMessage);

                var payload = ParsePayload(sb.ToString());
                if (payload != null) await HandlePayloadAsync(payload, ct);
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex)
            {
                await FireAsync(Error, ex);
                await ReconnectAsync(ct);
                return;
            }
        }
        disconnected:
        IsConnected = false;
        await FireAsync(Disconnected);
    }

    // ── Payload handler ─────────────────────────────────────────────────────────
    private async Task HandlePayloadAsync(GatewayPayload payload, CancellationToken ct)
    {
        if (payload.S.HasValue) _seq = payload.S.Value;

        switch (payload.Op)
        {
            case GatewayOpcode.Hello:
                _heartbeatInterval = payload.D?["heartbeatInterval"]?.GetValue<int>() ?? 30_000;
                StartHeartbeat();
                await IdentifyAsync(ct);
                break;

            case GatewayOpcode.HeartbeatAck:
                _heartbeatAcked = true;
                break;

            case GatewayOpcode.Reconnect:
                await ReconnectAsync(ct);
                break;

            case GatewayOpcode.InvalidSession:
                SessionId = "";
                await Task.Delay(2000, ct);
                await IdentifyAsync(ct);
                break;

            case GatewayOpcode.Dispatch:
                await DispatchEventAsync(payload.T ?? "", payload.D);
                break;
        }
    }

    // ── Identify ────────────────────────────────────────────────────────────────
    private async Task IdentifyAsync(CancellationToken ct)
    {
        var d = JsonNode.Parse(JsonSerializer.Serialize(new
        {
            token    = _token,
            intents  = _intents.ToArray(),
            properties = new { os = Environment.OSVersion.Platform.ToString(), sdk = "NexVoice.Bot.SDK/1.0" }
        }));

        var op = string.IsNullOrEmpty(SessionId) ? GatewayOpcode.Identify : GatewayOpcode.Resume;
        if (op == GatewayOpcode.Resume)
        {
            var rd = JsonNode.Parse(JsonSerializer.Serialize(new { token = _token, sessionId = SessionId, seq = _seq }));
            await SendAsync(new GatewayPayload { Op = op, D = rd }, ct);
        }
        else
        {
            await SendAsync(new GatewayPayload { Op = op, D = d }, ct);
        }
    }

    // ── Heartbeat ───────────────────────────────────────────────────────────────
    private void StartHeartbeat()
    {
        _heartbeatTimer?.Dispose();
        _heartbeatTimer = new Timer(async _ =>
        {
            if (!_heartbeatAcked)
            {
                await ReconnectAsync(_cts.Token);
                return;
            }
            _heartbeatAcked = false;
            var d = JsonValue.Create(_seq > 0 ? (object)_seq : null);
            await SendAsync(new GatewayPayload { Op = GatewayOpcode.Heartbeat, D = d });
        }, null, _heartbeatInterval, _heartbeatInterval);
    }

    // ── Reconnect ───────────────────────────────────────────────────────────────
    private async Task ReconnectAsync(CancellationToken ct)
    {
        _heartbeatTimer?.Dispose();
        IsConnected = false;
        try { _ws?.Abort(); } catch { }
        _ws = null;

        int backoff = 1000;
        while (!ct.IsCancellationRequested)
        {
            try
            {
                _ws = new ClientWebSocket();
                _ws.Options.SetRequestHeader("Authorization", $"Bot {_token}");
                await _ws.ConnectAsync(new Uri(_gatewayUrl), ct);
                _ = Task.Run(() => ReceiveLoopAsync(ct), ct);
                await FireAsync(Reconnected);
                return;
            }
            catch
            {
                await Task.Delay(backoff, ct);
                backoff = Math.Min(backoff * 2, 60_000);
            }
        }
    }

    // ── Event dispatcher ────────────────────────────────────────────────────────
    private async Task DispatchEventAsync(string eventName, JsonNode? data)
    {
        try
        {
            switch (eventName)
            {
                case "READY":
                {
                    var e = Deserialize<ServerReadyEvent>(data);
                    if (e != null) { BotUser = e.BotUser; SessionId = e.SessionId; IsConnected = true; }
                    await FireAsync(Ready, e);
                    break;
                }
                case "MESSAGE_CREATE":    await FireAsync(MessageCreate,    Deserialize<MessageCreateEvent>(data));    break;
                case "MESSAGE_DELETE":    await FireAsync(MessageDelete,    Deserialize<MessageDeleteEvent>(data));    break;
                case "CHANNEL_CREATE":    await FireAsync(ChannelCreate,    Deserialize<ChannelCreateEvent>(data));    break;
                case "CHANNEL_DELETE":    await FireAsync(ChannelDelete,    Deserialize<ChannelDeleteEvent>(data));    break;
                case "CHANNEL_UPDATE":    await FireAsync(ChannelUpdate,    Deserialize<ChannelUpdateEvent>(data));    break;
                case "USER_JOIN":         await FireAsync(UserJoin,         Deserialize<UserJoinEvent>(data));         break;
                case "USER_LEAVE":        await FireAsync(UserLeave,        Deserialize<UserLeaveEvent>(data));        break;
                case "USER_UPDATE":       await FireAsync(UserUpdate,       Deserialize<UserUpdateEvent>(data));       break;
                case "VOICE_JOIN":        await FireAsync(VoiceJoin,        Deserialize<VoiceJoinEvent>(data));        break;
                case "VOICE_LEAVE":       await FireAsync(VoiceLeave,       Deserialize<VoiceLeaveEvent>(data));       break;
                case "VOICE_MOVE":        await FireAsync(VoiceMove,        Deserialize<VoiceMoveEvent>(data));        break;
                case "VOICE_STATE_UPDATE":await FireAsync(VoiceStateUpdate, Deserialize<VoiceStateUpdateEvent>(data)); break;
                case "ROLE_UPDATE":       await FireAsync(RoleUpdate,       Deserialize<RoleUpdateEvent>(data));       break;
                case "TYPING_START":      await FireAsync(TypingStart,      Deserialize<TypingStartEvent>(data));      break;
                case "TYPING_STOP":       await FireAsync(TypingStop,       Deserialize<TypingStopEvent>(data));       break;
                case "STREAM_START":      await FireAsync(StreamStart,      Deserialize<StreamStartEvent>(data));      break;
                case "STREAM_STOP":       await FireAsync(StreamStop,       Deserialize<StreamStopEvent>(data));       break;
                case "INTERACTION_CREATE":await FireAsync(InteractionCreate,Deserialize<InteractionCreateEvent>(data));break;
                case "DM_RECEIVED":       await FireAsync(DirectMessage,    Deserialize<DirectMessageEvent>(data));    break;
            }
        }
        catch (Exception ex) { await FireAsync(Error, ex); }
    }

    // ── Helpers ─────────────────────────────────────────────────────────────────
    private static GatewayPayload? ParsePayload(string json)
    {
        var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        return new GatewayPayload
        {
            Op = (GatewayOpcode)root.GetProperty("op").GetInt32(),
            D  = root.TryGetProperty("d",  out var d) ? JsonNode.Parse(d.GetRawText()) : null,
            S  = root.TryGetProperty("s",  out var s) && s.ValueKind == JsonValueKind.Number ? s.GetInt32() : null,
            T  = root.TryGetProperty("t",  out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() : null,
        };
    }

    private static T? Deserialize<T>(JsonNode? node) where T : class
    {
        if (node == null) return null;
        return JsonSerializer.Deserialize<T>(node.ToJsonString(), _json);
    }

    private static async Task FireAsync<T>(Func<T, Task>? ev, T? arg) where T : class
    {
        if (ev == null || arg == null) return;
        foreach (var handler in ev.GetInvocationList().Cast<Func<T, Task>>())
            await handler(arg);
    }

    private static async Task FireAsync(Func<Task>? ev)
    {
        if (ev == null) return;
        foreach (var handler in ev.GetInvocationList().Cast<Func<Task>>())
            await handler();
    }

    public async ValueTask DisposeAsync()
    {
        await DisconnectAsync();
        _heartbeatTimer?.Dispose();
        _ws?.Dispose();
        _sendLock.Dispose();
    }
}
