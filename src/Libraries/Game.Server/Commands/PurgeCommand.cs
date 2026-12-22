using CommandLine;
using Pallasite.API.Game;
using Pallasite.API.Game.World;
using Pallasite.Core.Utils;

namespace Pallasite.Game.Commands;

[Command("purge", "Remove all mobs and around yourself")]
public class PurgeCommand : ICommandHandler<PurgeCommandOptions>
{
    public Task ExecuteAsync(CommandContext<PurgeCommandOptions> context)
    {
        const int MAX_DISTANCE = 10000;
        var p = context.Player;
        var all = context.Arguments.Argument == PurgeCommandOption.ALL;
        foreach (var e in context.Player.Map!.Entities)
        {
            if (e is IPlayerEntity) continue;
            var distance = MathUtils.Distance(e.PositionX, e.PositionY, p.PositionX, p.PositionY);

            if (!all && distance >= MAX_DISTANCE) continue;

            context.Player.Map.DespawnEntity(e);
        }

        return Task.CompletedTask;
    }
}

public class PurgeCommandOptions
{
    [Value(0, HelpText = "If \"all\" => Will remove all on the current map")]
    public PurgeCommandOption? Argument { get; set; }
}

public enum PurgeCommandOption
{
    UNKNOWN = 0,
    ALL = 1
}