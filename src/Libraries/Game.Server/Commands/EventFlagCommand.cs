using CommandLine;
using Pallasite.API.Game;

namespace Pallasite.Game.Commands;

[Command("eventflag", "Shows a flag of the server, or sets it: /eventflag <name> [value]")]
internal sealed class EventFlagCommand(ServerFlags flags) : ICommandHandler<EventFlagCommandOptions>
{
    public Task ExecuteAsync(CommandContext<EventFlagCommandOptions> context)
    {
        var (name, value) = (context.Arguments.Name, context.Arguments.Value);
        if (string.IsNullOrEmpty(name) || name.Length > Pallasite.Game.Persistence.Entities.GameFlag.MaxNameLength)
        {
            context.Player.SendText(Texts.Gm.FlagName);
            return Task.CompletedTask;
        }

        if (value is { } set) flags.Set(name, set);
        context.Player.SendText(Texts.Gm.FlagValue, name, flags.Get(name));
        return Task.CompletedTask;
    }
}

internal sealed class EventFlagCommandOptions
{
    [Value(0)] public string? Name { get; set; }
    [Value(1)] public long? Value { get; set; }
}
