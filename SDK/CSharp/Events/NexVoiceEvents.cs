// ─────────────────────────────────────────────────────────────────────────────
//  NexVoiceEvents.cs  –  All gateway event payloads
// ─────────────────────────────────────────────────────────────────────────────
using NexVoice.Bot.SDK.Models;

namespace NexVoice.Bot.SDK.Events;

public abstract class NexEvent
{
    public DateTime Timestamp { get; } = DateTime.UtcNow;
}

// ── Message Events ─────────────────────────────────────────────────────────────
public sealed class MessageCreateEvent : NexEvent
{
    public NexMessage Message   { get; init; } = new();
    public NexServer  Server    { get; init; } = new();
}

public sealed class MessageDeleteEvent : NexEvent
{
    public ulong  MessageId { get; init; }
    public ushort ChannelId { get; init; }
    public uint   ServerId  { get; init; }
}

// ── Channel Events ─────────────────────────────────────────────────────────────
public sealed class ChannelCreateEvent : NexEvent
{
    public NexChannel Channel { get; init; } = new();
    public uint       ServerId{ get; init; }
}

public sealed class ChannelDeleteEvent : NexEvent
{
    public ushort ChannelId { get; init; }
    public uint   ServerId  { get; init; }
}

public sealed class ChannelUpdateEvent : NexEvent
{
    public NexChannel Channel  { get; init; } = new();
    public NexChannel Previous { get; init; } = new();
}

// ── User Events ────────────────────────────────────────────────────────────────
public sealed class UserJoinEvent : NexEvent
{
    public NexUser User     { get; init; } = new();
    public uint    ServerId { get; init; }
}

public sealed class UserLeaveEvent : NexEvent
{
    public NexUser User     { get; init; } = new();
    public uint    ServerId { get; init; }
}

public sealed class UserUpdateEvent : NexEvent
{
    public NexUser User     { get; init; } = new();
    public NexUser Previous { get; init; } = new();
}

// ── Voice Events ───────────────────────────────────────────────────────────────
public sealed class VoiceJoinEvent : NexEvent
{
    public NexUser    User      { get; init; } = new();
    public NexChannel Channel   { get; init; } = new();
    public uint       ServerId  { get; init; }
}

public sealed class VoiceLeaveEvent : NexEvent
{
    public NexUser    User      { get; init; } = new();
    public NexChannel Channel   { get; init; } = new();
    public uint       ServerId  { get; init; }
}

public sealed class VoiceMoveEvent : NexEvent
{
    public NexUser    User        { get; init; } = new();
    public NexChannel OldChannel  { get; init; } = new();
    public NexChannel NewChannel  { get; init; } = new();
    public uint       ServerId    { get; init; }
}

public sealed class VoiceStateUpdateEvent : NexEvent
{
    public NexVoiceState State   { get; init; } = new();
    public uint          ServerId{ get; init; }
}

// ── Role / Permission Events ────────────────────────────────────────────────────
public sealed class RoleUpdateEvent : NexEvent
{
    public NexUser User    { get; init; } = new();
    public string  OldRole { get; init; } = "";
    public string  NewRole { get; init; } = "";
    public uint    ServerId{ get; init; }
}

// ── Typing Events ───────────────────────────────────────────────────────────────
public sealed class TypingStartEvent : NexEvent
{
    public NexUser User      { get; init; } = new();
    public ushort  ChannelId { get; init; }
    public uint    ServerId  { get; init; }
}

public sealed class TypingStopEvent : NexEvent
{
    public NexUser User      { get; init; } = new();
    public ushort  ChannelId { get; init; }
    public uint    ServerId  { get; init; }
}

// ── Stream Events ───────────────────────────────────────────────────────────────
public sealed class StreamStartEvent : NexEvent
{
    public NexUser    User      { get; init; } = new();
    public NexChannel Channel   { get; init; } = new();
    public uint       ServerId  { get; init; }
    public string     StreamUrl { get; init; } = "";
}

public sealed class StreamStopEvent : NexEvent
{
    public NexUser User      { get; init; } = new();
    public uint    ServerId  { get; init; }
}

// ── Server Events ───────────────────────────────────────────────────────────────
public sealed class ServerReadyEvent : NexEvent
{
    public NexServer            Server   { get; init; } = new();
    public NexUser              BotUser  { get; init; } = new();
    public string               SessionId{ get; init; } = "";
}

// ── Slash Command Interaction ────────────────────────────────────────────────────
public sealed class InteractionCreateEvent : NexEvent
{
    public NexInteraction Interaction { get; init; } = new();
    public uint           ServerId    { get; init; }
}

// ── Direct Message ─────────────────────────────────────────────────────────────
public sealed class DirectMessageEvent : NexEvent
{
    public NexUser  From    { get; init; } = new();
    public string   Content { get; init; } = "";
}
