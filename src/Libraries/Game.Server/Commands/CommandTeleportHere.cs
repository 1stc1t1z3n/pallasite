using CommandLine;
using Pallasite.API.Game;
using Pallasite.API.Game.World;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.Commands;

[Command("tphere", "Teleports you to a player")]
public class CommandTeleportHere : ICommandHandler<TeleportHereOptions>
{
    private readonly IWorld _world;

    public CommandTeleportHere(IWorld world)
    {
        _world = world;
    }

    public Task ExecuteAsync(CommandContext<TeleportHereOptions> ctx)
    {
        var target = _world.GetPlayer(ctx.Arguments.Target);

        if (target is null)
        {
            ctx.Player.SendText(Texts.Gm.TargetNotFound);
        }
        else
        {
            ctx.Player.SendText(Texts.Gm.TeleportingHere, target.Name);
            // the staff goes where he is, even to a map that is not open: the one way that does
            if (target is PlayerEntity summoned) summoned.Summon(ctx.Player.PositionX, ctx.Player.PositionY);
            else target.Teleport(ctx.Player.PositionX, ctx.Player.PositionY);
        }

        return Task.CompletedTask;
    }
}

public class TeleportHereOptions
{
    [Value(0)] public string Target { get; set; } = "";
}