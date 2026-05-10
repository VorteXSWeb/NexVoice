// ─────────────────────────────────────────────────────────────────────────────
//  NexVoiceClient.cs  –  The top-level Bot client
//
//  Usage:
//      var bot = new NexVoiceClient("MY_TOKEN", "http://localhost:9988");
//      bot.OnMessage(async ctx => {
//          if (ctx.Content == "!ping") await ctx.ReplyAsync("Pong!");
//      });
//      bot.AddCommand(SlashCommand.Create("ban")
//          .Description("Ban a user")
//          .AddUserOption("user", "The user to ban", required: true)
//          .AddStringOption("reason", "Ban reason")
//          .RequireRole("admin")
//          .OnExecute(async (i, r) => {
//              var uid = i.GetUserId("user");
//              await bot.Rest.BanUserAsync(uid, i.GetString("reason"));
//              await r.ReplySuccessAsync("User banned.");
//          }));
//      await bot.StartAsync();
// ─────────────────────────────────────────────────────────────────────────────
using NexVoice.Bot.SDK.Commands;
using NexVoice.Bot.SDK.Events;
using NexVoice.Bot.SDK.Models;

namespace NexVoice.Bot.SDK;

public sealed class NexVoiceClient : IAsyncDisposable
{
    // ── Public surfaces ────────────────────────────────────────────────────────
    public NexVoiceRestClient   Rest    { get; }
    public NexVoiceGateway      Gateway { get; }
    public CommandRegistry      Commands{ get; } = new();

    public NexUser?  BotUser    => Gateway.BotUser;
    public bool      IsReady    { get; private set; }
    public string    ServerUrl  { get; }

    // ── Events (async) ─────────────────────────────────────────────────────────
    public event Func<MessageContext, Task>?      MessageReceived;
    public event Func<UserJoinEvent,  Task>?      UserJoined;
    public event Func<UserLeaveEvent, Task>?      UserLeft;
    public event Func<VoiceJoinEvent, Task>?      UserVoiceJoined;
    public event Func<VoiceLeaveEvent,Task>?      UserVoiceLeft;
    public event Func<ServerReadyEvent, Task>?    ReadyReceived;

    private readonly string _token;

    public NexVoiceClient(string token, string serverUrl)
    {
        _token    = token;
        ServerUrl = serverUrl;
        Rest      = new NexVoiceRestClient(token, serverUrl);
        Gateway   = new NexVoiceGateway(token, serverUrl);

        // Wire gateway events to this client's handlers
        Gateway.Ready            += OnReadyAsync;
        Gateway.MessageCreate    += OnMessageCreateAsync;
        Gateway.UserJoin         += e  => FireAsync(UserJoined, e);
        Gateway.UserLeave        += e  => FireAsync(UserLeft, e);
        Gateway.VoiceJoin        += e  => FireAsync(UserVoiceJoined, e);
        Gateway.VoiceLeave       += e  => FireAsync(UserVoiceLeft, e);
        Gateway.InteractionCreate+= OnInteractionAsync;
    }

    // ── Fluent API ─────────────────────────────────────────────────────────────
    /// <summary>Subscribe to all incoming messages (simple handler).</summary>
    public NexVoiceClient OnMessage(Func<MessageContext, Task> handler)
    {
        MessageReceived += handler;
        return this;
    }
    public NexVoiceClient OnMessage(Action<MessageContext> handler)
    {
        MessageReceived += ctx => { handler(ctx); return Task.CompletedTask; };
        return this;
    }

    /// <summary>Register a slash command.</summary>
    public NexVoiceClient AddCommand(SlashCommand cmd)
        { Commands.Register(cmd); return this; }
    public NexVoiceClient AddCommand(SlashCommand.CommandBuilder b)
        { Commands.Register(b.Build()); return this; }

    /// <summary>Connect to the gateway and block until cancelled.</summary>
    public async Task StartAsync(CancellationToken ct = default)
    {
        await Gateway.ConnectAsync(ct);
        await RegisterCommandsAsync();
        await Task.Delay(Timeout.Infinite, ct).ConfigureAwait(false);
    }

    /// <summary>Connect but return immediately (for hosted scenarios).</summary>
    public async Task ConnectAsync(CancellationToken ct = default)
    {
        await Gateway.ConnectAsync(ct);
        await RegisterCommandsAsync();
    }

    // ── Shortcut send helpers ──────────────────────────────────────────────────
    public Task<NexMessage?> SendMessageAsync(ushort channelId, string content, NexEmbed? embed = null)
        => Rest.SendMessageAsync(channelId, content, embed);

    public Task<bool> KickAsync(uint userId, string reason = "")
        => Rest.KickUserAsync(userId, reason);

    public Task<bool> BanAsync(uint userId, string reason = "", int durationSeconds = 0)
        => Rest.BanUserAsync(userId, reason, durationSeconds);

    public Task<bool> MoveAsync(uint userId, ushort channelId)
        => Rest.MoveUserAsync(userId, channelId);

    // ── Internal handlers ──────────────────────────────────────────────────────
    private async Task OnReadyAsync(ServerReadyEvent e)
    {
        IsReady = true;
        if (ReadyReceived != null) await ReadyReceived(e);
        Console.WriteLine($"[NexVoice] Ready as {e.BotUser.Nickname} on {e.Server.Name}");
    }

    private async Task OnMessageCreateAsync(MessageCreateEvent e)
    {
        if (MessageReceived == null) return;
        var ctx = new MessageContext(e.Message, this);
        await FireAsync(MessageReceived, ctx);
    }

    private async Task OnInteractionAsync(InteractionCreateEvent e)
    {
        var responder = new InteractionResponder(
            async (content, embed) => await Rest.SendMessageAsync(e.Interaction.ChannelId, content, embed),
            async text             => await Rest.SendMessageAsync(e.Interaction.ChannelId, $"*{text}*"));

        var dispatched = await Commands.TryDispatchAsync(e.Interaction, responder);
        if (!dispatched)
            await responder.ReplyErrorAsync($"Unknown command: `/{e.Interaction.CommandName}`");
    }

    private async Task RegisterCommandsAsync()
    {
        foreach (var (_, cmd) in Commands.Commands)
        {
            await Rest.RegisterCommandAsync(new
            {
                name        = cmd.Name,
                description = cmd.Description,
                options     = cmd.Options,
                requiredRole= cmd.RequiredRole,
            });
        }
    }

    private static async Task FireAsync<T>(Func<T, Task>? ev, T arg)
    {
        if (ev == null) return;
        foreach (var h in ev.GetInvocationList().Cast<Func<T, Task>>())
            await h(arg);
    }

    public async ValueTask DisposeAsync()
    {
        await Gateway.DisposeAsync();
        Rest.Dispose();
    }
}

// ── Message context (rich wrapper around a received message) ──────────────────
public sealed class MessageContext
{
    private readonly NexVoiceClient _client;

    public NexMessage Message   { get; }
    public NexUser    Author    => Message.Author;
    public string     Content   => Message.Content;
    public ushort     ChannelId => Message.ChannelId;
    public ulong      MessageId => Message.Id;
    public bool       IsBot     => Author.Nickname.EndsWith("[BOT]", StringComparison.OrdinalIgnoreCase);

    public MessageContext(NexMessage message, NexVoiceClient client)
    {
        Message = message;
        _client = client;
    }

    public Task<NexMessage?> ReplyAsync(string content, NexEmbed? embed = null)
        => _client.Rest.SendMessageAsync(ChannelId, content, embed);

    public Task<NexMessage?> ReplyEmbedAsync(NexEmbed embed)
        => _client.Rest.SendMessageAsync(ChannelId, "", embed);

    public Task<NexMessage?> ReplySuccessAsync(string text)
        => ReplyEmbedAsync(NexEmbed.Success("✅", text));

    public Task<NexMessage?> ReplyErrorAsync(string text)
        => ReplyEmbedAsync(NexEmbed.Error("❌ Error", text));

    public Task<bool> DeleteAsync()
        => _client.Rest.DeleteMessageAsync(ChannelId, MessageId);

    public Task<bool> KickAuthorAsync(string reason = "")
        => _client.Rest.KickUserAsync(Author.Id, reason);

    public Task<bool> BanAuthorAsync(string reason = "", int seconds = 0)
        => _client.Rest.BanUserAsync(Author.Id, reason, seconds);

    public bool StartsWithPrefix(string prefix, out string rest)
    {
        if (Content.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            rest = Content[prefix.Length..].Trim();
            return true;
        }
        rest = "";
        return false;
    }
}
