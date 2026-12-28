using CommandLine;
using Pallasite.API.Game;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.World;

namespace Pallasite.Game.Commands;

[Command("hp", "Set Hp to other players")]
public class HpCommand : ICommandHandler<HpOtherOptions>
{
    private readonly IWorld _world;

    public HpCommand(IWorld world)
    {
        _world = world;
    }

    public Task ExecuteAsync(CommandContext<HpOtherOptions> context)
    {
        var target = context.Player;
        if (!string.IsNullOrWhiteSpace(context.Arguments.Target))
        {
            target = _world.GetPlayer(context.Arguments.Target);
        }

        if (target is null)
        {
            context.Player.SendText(Texts.Gm.TargetNotFound);
        }
        else
        {
            var before = target.GetPoint(EPoint.HP);
            target.AddPoint(EPoint.HP, context.Arguments.Value);
            target.SendPoints();
            GmCommandChange.Note($"{target.Name}: hp {before} -> {target.GetPoint(EPoint.HP)}");
        }

        return Task.CompletedTask;
    }
}

public class HpOtherOptions
{
    [Value(0)] public int Value { get; set; }

    [Value(1)] public string? Target { get; set; }
}
