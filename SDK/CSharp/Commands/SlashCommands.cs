// ─────────────────────────────────────────────────────────────────────────────
//  SlashCommands.cs  –  Slash command builder, registry, and response helpers
// ─────────────────────────────────────────────────────────────────────────────
using System.Text.Json.Serialization;
using NexVoice.Bot.SDK.Models;

namespace NexVoice.Bot.SDK.Commands;

// ── Option types (mirrors Discord's ApplicationCommandOptionType) ──────────────
public enum CommandOptionType
{
    SubCommand      = 1,
    SubCommandGroup = 2,
    String          = 3,
    Integer         = 4,
    Boolean         = 5,
    User            = 6,
    Channel         = 7,
    Role            = 8,
    Mentionable     = 9,
    Number          = 10,
}

// ── Option definition ──────────────────────────────────────────────────────────
public sealed class CommandOption
{
    [JsonPropertyName("name")]        public string            Name        { get; set; } = "";
    [JsonPropertyName("description")] public string            Description { get; set; } = "";
    [JsonPropertyName("type")]        public CommandOptionType Type        { get; set; }
    [JsonPropertyName("required")]    public bool              Required    { get; set; }
    [JsonPropertyName("choices")]     public CommandChoice[]   Choices     { get; set; } = [];
    [JsonPropertyName("options")]     public CommandOption[]   Options     { get; set; } = []; // subcommand children
}

public sealed class CommandChoice
{
    [JsonPropertyName("name")]  public string Name  { get; set; } = "";
    [JsonPropertyName("value")] public object Value { get; set; } = "";
}

// ── Slash command definition ───────────────────────────────────────────────────
public sealed class SlashCommand
{
    public string          Name            { get; private set; } = "";
    public string          Description     { get; private set; } = "";
    public string          RequiredRole    { get; private set; } = "member";
    public CommandOption[] Options         { get; private set; } = [];

    private Func<NexInteraction, InteractionResponder, Task>? _handler;

    private SlashCommand() { }

    public static CommandBuilder Create(string name) => new(name);

    internal Task InvokeAsync(NexInteraction i, InteractionResponder r) =>
        _handler?.Invoke(i, r) ?? Task.CompletedTask;

    // ── Fluent builder ─────────────────────────────────────────────────────────
    public sealed class CommandBuilder
    {
        private readonly SlashCommand _cmd = new();

        internal CommandBuilder(string name) { _cmd.Name = name; }

        public CommandBuilder Description(string desc)        { _cmd.Description   = desc; return this; }
        public CommandBuilder RequireRole(string role)         { _cmd.RequiredRole  = role; return this; }
        public CommandBuilder AddOption(CommandOption option)  { _cmd.Options = [.._cmd.Options, option]; return this; }

        public CommandBuilder AddStringOption(string name, string desc, bool required = false)
            => AddOption(new CommandOption { Name = name, Description = desc, Type = CommandOptionType.String, Required = required });

        public CommandBuilder AddUserOption(string name, string desc, bool required = false)
            => AddOption(new CommandOption { Name = name, Description = desc, Type = CommandOptionType.User, Required = required });

        public CommandBuilder AddIntOption(string name, string desc, bool required = false, CommandChoice[]? choices = null)
            => AddOption(new CommandOption { Name = name, Description = desc, Type = CommandOptionType.Integer, Required = required, Choices = choices ?? [] });

        public CommandBuilder AddBoolOption(string name, string desc, bool required = false)
            => AddOption(new CommandOption { Name = name, Description = desc, Type = CommandOptionType.Boolean, Required = required });

        public CommandBuilder OnExecute(Func<NexInteraction, InteractionResponder, Task> handler)
            { _cmd._handler = handler; return this; }

        public CommandBuilder OnExecute(Action<NexInteraction, InteractionResponder> handler)
            { _cmd._handler = (i, r) => { handler(i, r); return Task.CompletedTask; }; return this; }

        public SlashCommand Build() => _cmd;
    }
}

// ── Command registry ─────────────────────────────────────────────────────────
public sealed class CommandRegistry
{
    private readonly Dictionary<string, SlashCommand> _commands = new(StringComparer.OrdinalIgnoreCase);

    public void Register(SlashCommand cmd)        => _commands[cmd.Name] = cmd;
    public void Register(SlashCommand.CommandBuilder b) => Register(b.Build());

    public IReadOnlyDictionary<string, SlashCommand> Commands => _commands;

    public async Task<bool> TryDispatchAsync(NexInteraction interaction, InteractionResponder responder)
    {
        if (!_commands.TryGetValue(interaction.CommandName, out var cmd)) return false;
        await cmd.InvokeAsync(interaction, responder);
        return true;
    }
}

// ── Interaction responder (injected into command handler) ────────────────────
public sealed class InteractionResponder
{
    private readonly Func<string, NexEmbed?, Task> _reply;
    private readonly Func<string, Task>            _replyEphemeral;
    private bool _replied;

    public InteractionResponder(
        Func<string, NexEmbed?, Task> reply,
        Func<string, Task>            replyEphemeral)
    {
        _reply          = reply;
        _replyEphemeral = replyEphemeral;
    }

    public async Task ReplyAsync(string content, NexEmbed? embed = null)
    {
        _replied = true;
        await _reply(content, embed);
    }

    public async Task ReplyEphemeralAsync(string content)
    {
        _replied = true;
        await _replyEphemeral(content);
    }

    public async Task ReplyEmbedAsync(NexEmbed embed)
        => await ReplyAsync("", embed);

    public async Task ReplySuccessAsync(string message)
        => await ReplyAsync("", NexEmbed.Success("✅ Success", message));

    public async Task ReplyErrorAsync(string message)
        => await ReplyAsync("", NexEmbed.Error("❌ Error", message));

    public bool HasReplied => _replied;
}

// ── Helper: option extraction ─────────────────────────────────────────────────
public static class InteractionExtensions
{
    public static string  GetString (this NexInteraction i, string name, string  fallback = "") =>
        i.Options.TryGetValue(name, out var v) ? v?.ToString() ?? fallback : fallback;

    public static int     GetInt    (this NexInteraction i, string name, int     fallback = 0) =>
        i.Options.TryGetValue(name, out var v) && v is System.Text.Json.JsonElement je ? je.GetInt32() : fallback;

    public static bool    GetBool   (this NexInteraction i, string name, bool    fallback = false) =>
        i.Options.TryGetValue(name, out var v) && v is System.Text.Json.JsonElement jb ? jb.GetBoolean() : fallback;

    public static uint    GetUserId (this NexInteraction i, string name) =>
        uint.TryParse(i.GetString(name), out var id) ? id : 0;
}
