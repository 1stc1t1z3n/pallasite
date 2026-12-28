using CommandLine;
using Pallasite.Game.Persistence;
using Pallasite.API.Game;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.World;

namespace Pallasite.Game.Commands;

[Command("level", "Sets the level of the current player or of another player")]
public class LevelCommand : ICommandHandler<LevelCommandOptions>
{
    private readonly IWorld _world;

    public LevelCommand(IWorld world)
    {
        _world = world;
    }

    public Task ExecuteAsync(CommandContext<LevelCommandOptions> context)
    {
        var target = !string.IsNullOrWhiteSpace(context.Arguments.Target)
            ? _world.GetPlayer(context.Arguments.Target)
            : context.Player;

        if (target is null)
        {
            context.Player.SendText(Texts.Gm.TargetNotFound);
        }
        else
        {
            var before = target.GetPoint(EPoint.LEVEL);
            target.SetPoint(EPoint.LEVEL, context.Arguments.Level);
            target.SendPoints();
            GmCommandChange.Note($"{target.Name}: level {before} -> {target.GetPoint(EPoint.LEVEL)}");
        }

        return Task.CompletedTask;
    }
}

public class LevelCommandOptions
{
    [Value(0, Required = true)] public byte Level { get; set; }

    [Value(1)] public string? Target { get; set; }
}
