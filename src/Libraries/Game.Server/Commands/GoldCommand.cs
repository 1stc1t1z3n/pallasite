using CommandLine;
using Pallasite.Game.Persistence;
using Pallasite.API.Game;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.World;

namespace Pallasite.Game.Commands;

[Command("gold", "Adds the given amount of gold")]
public class GoldCommand : ICommandHandler<GoldCommandOptions>
{
    private readonly IWorld _world;

    public GoldCommand(IWorld world)
    {
        _world = world;
    }

    public Task ExecuteAsync(CommandContext<GoldCommandOptions> context)
    {
        var target = context.Player;
        if (!string.IsNullOrWhiteSpace(context.Arguments.Target))
        {
            target = _world.GetPlayer(context.Arguments.Target);
        }

        if (target is null)
        {
            context.Player.SendText(Texts.Gm.TargetNotFound);
            return Task.CompletedTask;
        }

        if (YangLimit.RefusesAdding(target.GetPoint(EPoint.GOLD), context.Arguments.Value))
        {
            context.Player.SendText(Texts.Gm.YangTooMuch);
            return Task.CompletedTask;
        }

        var before = target.GetPoint(EPoint.GOLD);
        target.AddPoint(EPoint.GOLD, context.Arguments.Value);
        target.SendPoints();
        GmCommandChange.Note($"{target.Name}: yang {before} -> {target.GetPoint(EPoint.GOLD)}");

        return Task.CompletedTask;
    }
}

public class GoldCommandOptions
{
    [Value(0)] public int Value { get; set; }

    [Value(1)] public string? Target { get; set; }
}
