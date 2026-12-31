using CommandLine;
using Pallasite.API.Game;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.Commands;

/// <summary>The client's PvP mode buttons send this chat command, with the mode's number (docs/design/combat/pvp-modes.md)</summary>
[Command("pkmode", "Choose your PvP mode: 0 peaceful, 1 revenge, 2 free, 4 guild")]
[CommandNoPermission]
public class PkModeCommand : ICommandHandler<PkModeOptions>
{
    public Task ExecuteAsync(CommandContext<PkModeOptions> context)
    {
        if (context.Player is PlayerEntity player && int.TryParse(context.Arguments.Mode, out var mode))
            player.ChoosePvpMode(mode);
        return Task.CompletedTask;
    }
}

public class PkModeOptions
{
    [Value(0, Required = false)] public string? Mode { get; set; }
}
