// ─────────────────────────────────────────────────────────────────────────────
//  NexVoiceModels.cs  –  Core data models for the NexVoice Bot SDK
// ─────────────────────────────────────────────────────────────────────────────
using System.Text.Json.Serialization;

namespace NexVoice.Bot.SDK.Models;

// ── User ─────────────────────────────────────────────────────────────────────
public sealed class NexUser
{
    [JsonPropertyName("id")]       public uint   Id        { get; init; }
    [JsonPropertyName("nickname")] public string Nickname  { get; init; } = "";
    [JsonPropertyName("role")]     public string Role      { get; init; } = "member";
    [JsonPropertyName("status")]   public string Status    { get; init; } = "online";
    [JsonPropertyName("avatarUrl")]public string AvatarUrl { get; init; } = "";
    [JsonPropertyName("bio")]      public string Bio       { get; init; } = "";
    [JsonPropertyName("channelId")]public ushort ChannelId { get; init; }
    [JsonPropertyName("isMuted")]  public bool   IsMuted   { get; init; }
    [JsonPropertyName("isDeafened")]public bool  IsDeafened{ get; init; }

    public bool IsAdmin => Role is "admin" or "owner";
    public bool IsOwner => Role == "owner";
}

// ── Channel ───────────────────────────────────────────────────────────────────
public sealed class NexChannel
{
    [JsonPropertyName("id")]          public ushort Id          { get; init; }
    [JsonPropertyName("name")]        public string Name        { get; init; } = "";
    [JsonPropertyName("description")] public string Description { get; init; } = "";
    [JsonPropertyName("type")]        public string Type        { get; init; } = "voice"; // voice | text | news | spacer
    [JsonPropertyName("parentId")]    public ushort ParentId    { get; init; }
    [JsonPropertyName("maxUsers")]    public ushort MaxUsers    { get; init; }
    [JsonPropertyName("sortOrder")]   public byte   SortOrder   { get; init; }
    [JsonPropertyName("isPermanent")] public bool   IsPermanent { get; init; }
    [JsonPropertyName("iconUrl")]     public string IconUrl     { get; init; } = "";
    [JsonPropertyName("requiredRole")]public string RequiredRole{ get; init; } = "guest";
    [JsonPropertyName("userCount")]   public int    UserCount   { get; init; }
}

// ── Message ───────────────────────────────────────────────────────────────────
public sealed class NexMessage
{
    [JsonPropertyName("id")]        public ulong     Id        { get; init; }
    [JsonPropertyName("channelId")] public ushort    ChannelId { get; init; }
    [JsonPropertyName("author")]    public NexUser   Author    { get; init; } = new();
    [JsonPropertyName("content")]   public string    Content   { get; init; } = "";
    [JsonPropertyName("timestamp")] public DateTime  Timestamp { get; init; }
    [JsonPropertyName("embeds")]    public NexEmbed[]Embeds    { get; init; } = [];
    [JsonPropertyName("reactions")] public int       Reactions { get; init; }
    [JsonPropertyName("isDeleted")] public bool      IsDeleted { get; init; }
}

// ── Embed ──────────────────────────────────────────────────────────────────────
public sealed class NexEmbed
{
    [JsonPropertyName("title")]       public string        Title       { get; set; } = "";
    [JsonPropertyName("description")] public string        Description { get; set; } = "";
    [JsonPropertyName("color")]       public uint          Color       { get; set; } = 0x5865F2;
    [JsonPropertyName("url")]         public string?       Url         { get; set; }
    [JsonPropertyName("thumbnail")]   public string?       Thumbnail   { get; set; }
    [JsonPropertyName("footer")]      public string?       Footer      { get; set; }
    [JsonPropertyName("fields")]      public EmbedField[]  Fields      { get; set; } = [];
    [JsonPropertyName("timestamp")]   public DateTime?     Timestamp   { get; set; }

    public static NexEmbed Success(string title, string desc) =>
        new() { Title = title, Description = desc, Color = 0x22C55E };
    public static NexEmbed Error(string title, string desc) =>
        new() { Title = title, Description = desc, Color = 0xED444D };
    public static NexEmbed Info(string title, string desc) =>
        new() { Title = title, Description = desc, Color = 0x3B82F6 };
}

public sealed class EmbedField
{
    [JsonPropertyName("name")]   public string Name   { get; set; } = "";
    [JsonPropertyName("value")]  public string Value  { get; set; } = "";
    [JsonPropertyName("inline")] public bool   Inline { get; set; }
}

// ── Server ─────────────────────────────────────────────────────────────────────
public sealed class NexServer
{
    [JsonPropertyName("id")]          public uint   Id          { get; init; }
    [JsonPropertyName("name")]        public string Name        { get; init; } = "";
    [JsonPropertyName("description")] public string Description { get; init; } = "";
    [JsonPropertyName("iconUrl")]     public string IconUrl     { get; init; } = "";
    [JsonPropertyName("bannerUrl")]   public string BannerUrl   { get; init; } = "";
    [JsonPropertyName("userCount")]   public int    UserCount   { get; init; }
    [JsonPropertyName("channelCount")]public int    ChannelCount{ get; init; }
    [JsonPropertyName("maxSlots")]    public int    MaxSlots    { get; init; }
    [JsonPropertyName("accentColor")] public uint   AccentColor { get; init; }
}

// ── Role ──────────────────────────────────────────────────────────────────────
public sealed class NexRole
{
    [JsonPropertyName("id")]       public uint   Id       { get; init; }
    [JsonPropertyName("name")]     public string Name     { get; init; } = "";
    [JsonPropertyName("color")]    public string Color    { get; init; } = "#5A7090";
    [JsonPropertyName("priority")] public int    Priority { get; init; }
}

// ── Voice State ────────────────────────────────────────────────────────────────
public sealed class NexVoiceState
{
    [JsonPropertyName("userId")]    public uint   UserId    { get; init; }
    [JsonPropertyName("channelId")] public ushort ChannelId { get; init; }
    [JsonPropertyName("isMuted")]   public bool   IsMuted   { get; init; }
    [JsonPropertyName("isDeafened")]public bool   IsDeafened{ get; init; }
    [JsonPropertyName("isSpeaking")]public bool   IsSpeaking{ get; init; }
}

// ── Slash Command Interaction ──────────────────────────────────────────────────
public sealed class NexInteraction
{
    [JsonPropertyName("id")]          public ulong        Id          { get; init; }
    [JsonPropertyName("commandName")] public string       CommandName { get; init; } = "";
    [JsonPropertyName("user")]        public NexUser      User        { get; init; } = new();
    [JsonPropertyName("channelId")]   public ushort       ChannelId   { get; init; }
    [JsonPropertyName("options")]     public Dictionary<string,object?> Options { get; init; } = [];
    [JsonPropertyName("token")]       public string       Token       { get; init; } = "";
}

// ── Webhook ────────────────────────────────────────────────────────────────────
public sealed class NexWebhook
{
    [JsonPropertyName("id")]        public uint   Id        { get; init; }
    [JsonPropertyName("name")]      public string Name      { get; init; } = "";
    [JsonPropertyName("url")]       public string Url       { get; init; } = "";
    [JsonPropertyName("channelId")] public ushort ChannelId { get; init; }
    [JsonPropertyName("token")]     public string Token     { get; init; } = "";
}
