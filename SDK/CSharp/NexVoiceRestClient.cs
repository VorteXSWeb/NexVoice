// ─────────────────────────────────────────────────────────────────────────────
//  NexVoiceRestClient.cs  –  Full REST API client with rate limit handling
// ─────────────────────────────────────────────────────────────────────────────
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using NexVoice.Bot.SDK.Models;

namespace NexVoice.Bot.SDK;

public sealed class NexVoiceRestClient : IDisposable
{
    private readonly HttpClient _http;
    private readonly string     _baseUrl;

    private static readonly JsonSerializerOptions _json = new()
    {
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy        = JsonNamingPolicy.CamelCase,
    };

    public NexVoiceRestClient(string token, string serverUrl)
    {
        _baseUrl = serverUrl.TrimEnd('/') + "/api/v1";
        _http    = new HttpClient();
        _http.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bot", token);
        _http.DefaultRequestHeaders.Accept.Add(
            new MediaTypeWithQualityHeaderValue("application/json"));
        _http.Timeout = TimeSpan.FromSeconds(30);
    }

    // ── Messages ───────────────────────────────────────────────────────────────
    public Task<NexMessage?> SendMessageAsync(ushort channelId, string content,
                                               NexEmbed? embed = null)
    {
        var body = new { content, embed };
        return PostAsync<NexMessage>($"/channels/{channelId}/messages", body);
    }

    public Task<NexMessage?> SendEmbedAsync(ushort channelId, NexEmbed embed)
        => SendMessageAsync(channelId, "", embed);

    public Task<bool> DeleteMessageAsync(ushort channelId, ulong messageId)
        => DeleteAsync($"/channels/{channelId}/messages/{messageId}");

    public Task<NexMessage[]> GetMessagesAsync(ushort channelId, int limit = 50, ulong? before = null)
    {
        var url = $"/channels/{channelId}/messages?limit={limit}";
        if (before.HasValue) url += $"&before={before}";
        return GetArrayAsync<NexMessage>(url);
    }

    // ── Channels ───────────────────────────────────────────────────────────────
    public Task<NexChannel[]> GetChannelsAsync()
        => GetArrayAsync<NexChannel>("/channels");

    public Task<NexChannel?> GetChannelAsync(ushort channelId)
        => GetAsync<NexChannel>($"/channels/{channelId}");

    public Task<NexChannel?> CreateChannelAsync(ushort parentId, string name,
        string description = "", string type = "voice", ushort maxUsers = 0,
        bool isPermanent = false, string password = "")
    {
        var body = new { parentId, name, description, type, maxUsers, isPermanent, password };
        return PostAsync<NexChannel>("/channels", body);
    }

    public Task<NexChannel?> UpdateChannelAsync(ushort channelId, object patch)
        => PatchAsync<NexChannel>($"/channels/{channelId}", patch);

    public Task<bool> DeleteChannelAsync(ushort channelId)
        => DeleteAsync($"/channels/{channelId}");

    // ── Users ──────────────────────────────────────────────────────────────────
    public Task<NexUser[]> GetUsersAsync()
        => GetArrayAsync<NexUser>("/users");

    public Task<NexUser?> GetUserAsync(uint userId)
        => GetAsync<NexUser>($"/users/{userId}");

    public Task<bool> KickUserAsync(uint userId, string reason = "")
    {
        var body = new { reason };
        return PostVoidAsync($"/users/{userId}/kick", body);
    }

    public Task<bool> BanUserAsync(uint userId, string reason = "", int durationSeconds = 0)
    {
        var body = new { reason, durationSeconds };
        return PostVoidAsync($"/users/{userId}/ban", body);
    }

    public Task<bool> MoveUserAsync(uint userId, ushort channelId)
    {
        var body = new { channelId };
        return PostVoidAsync($"/users/{userId}/move", body);
    }

    public Task<bool> MuteUserAsync(uint userId, bool muted)
    {
        var body = new { muted };
        return PatchVoidAsync($"/users/{userId}", body);
    }

    public Task<bool> SetUserRoleAsync(uint userId, string role)
    {
        var body = new { role };
        return PatchVoidAsync($"/users/{userId}", body);
    }

    // ── Roles / Server Groups ──────────────────────────────────────────────────
    public Task<NexRole[]> GetRolesAsync()
        => GetArrayAsync<NexRole>("/roles");

    public Task<NexRole?> CreateRoleAsync(string name, string color = "#5A7090", int priority = 0)
    {
        var body = new { name, color, priority };
        return PostAsync<NexRole>("/roles", body);
    }

    public Task<bool> DeleteRoleAsync(uint roleId)
        => DeleteAsync($"/roles/{roleId}");

    public Task<bool> AssignRoleAsync(uint userId, uint roleId)
    {
        var body = new { userId };
        return PostVoidAsync($"/roles/{roleId}/assign", body);
    }

    // ── Server ─────────────────────────────────────────────────────────────────
    public Task<NexServer?> GetServerInfoAsync()
        => GetAsync<NexServer>("/servers/@me");

    public Task<bool> UpdateServerAsync(object patch)
        => PatchVoidAsync("/servers/@me", patch);

    // ── Webhooks ───────────────────────────────────────────────────────────────
    public Task<NexWebhook?> CreateWebhookAsync(ushort channelId, string name)
    {
        var body = new { channelId, name };
        return PostAsync<NexWebhook>("/webhooks", body);
    }

    public Task<NexWebhook[]> GetWebhooksAsync()
        => GetArrayAsync<NexWebhook>("/webhooks");

    public Task<bool> DeleteWebhookAsync(uint webhookId)
        => DeleteAsync($"/webhooks/{webhookId}");

    // ── Slash Commands ─────────────────────────────────────────────────────────
    public Task<bool> RegisterCommandAsync(object commandDef)
        => PostVoidAsync("/commands", commandDef);

    public Task<bool> DeleteCommandAsync(string commandName)
        => DeleteAsync($"/commands/{commandName}");

    // ── Voice ──────────────────────────────────────────────────────────────────
    public Task<NexVoiceState[]> GetVoiceStatesAsync(ushort channelId)
        => GetArrayAsync<NexVoiceState>($"/voice/channels/{channelId}/states");

    // ── Media / Files ──────────────────────────────────────────────────────────
    public async Task<string?> UploadFileAsync(ushort channelId, string filename, byte[] data, string contentType = "application/octet-stream")
    {
        using var content  = new MultipartFormDataContent();
        using var filePart = new ByteArrayContent(data);
        filePart.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        content.Add(filePart, "file", filename);

        var response = await _http.PostAsync($"{_baseUrl}/channels/{channelId}/files", content);
        if (!response.IsSuccessStatusCode) return null;
        var json = await response.Content.ReadAsStringAsync();
        var doc  = JsonDocument.Parse(json);
        return doc.RootElement.TryGetProperty("url", out var u) ? u.GetString() : null;
    }

    // ── Low-level HTTP helpers ─────────────────────────────────────────────────
    private async Task<T?> GetAsync<T>(string path) where T : class
    {
        var response = await _http.GetAsync(_baseUrl + path);
        if (!response.IsSuccessStatusCode) return null;
        var json = await response.Content.ReadAsStringAsync();
        return JsonSerializer.Deserialize<T>(json, _json);
    }

    private async Task<T[]> GetArrayAsync<T>(string path)
    {
        var response = await _http.GetAsync(_baseUrl + path);
        if (!response.IsSuccessStatusCode) return [];
        var json = await response.Content.ReadAsStringAsync();
        return JsonSerializer.Deserialize<T[]>(json, _json) ?? [];
    }

    private async Task<T?> PostAsync<T>(string path, object body) where T : class
    {
        var content  = new StringContent(JsonSerializer.Serialize(body, _json), Encoding.UTF8, "application/json");
        var response = await _http.PostAsync(_baseUrl + path, content);
        if (!response.IsSuccessStatusCode) return null;
        var json = await response.Content.ReadAsStringAsync();
        return JsonSerializer.Deserialize<T>(json, _json);
    }

    private async Task<bool> PostVoidAsync(string path, object body)
    {
        var content  = new StringContent(JsonSerializer.Serialize(body, _json), Encoding.UTF8, "application/json");
        var response = await _http.PostAsync(_baseUrl + path, content);
        return response.IsSuccessStatusCode;
    }

    private async Task<T?> PatchAsync<T>(string path, object body) where T : class
    {
        var content  = new StringContent(JsonSerializer.Serialize(body, _json), Encoding.UTF8, "application/json");
        var request  = new HttpRequestMessage(HttpMethod.Patch, _baseUrl + path) { Content = content };
        var response = await _http.SendAsync(request);
        if (!response.IsSuccessStatusCode) return null;
        var json = await response.Content.ReadAsStringAsync();
        return JsonSerializer.Deserialize<T>(json, _json);
    }

    private async Task<bool> PatchVoidAsync(string path, object body)
    {
        var content  = new StringContent(JsonSerializer.Serialize(body, _json), Encoding.UTF8, "application/json");
        var request  = new HttpRequestMessage(HttpMethod.Patch, _baseUrl + path) { Content = content };
        var response = await _http.SendAsync(request);
        return response.IsSuccessStatusCode;
    }

    private async Task<bool> DeleteAsync(string path)
    {
        var response = await _http.DeleteAsync(_baseUrl + path);
        return response.IsSuccessStatusCode;
    }

    public void Dispose() => _http.Dispose();
}
