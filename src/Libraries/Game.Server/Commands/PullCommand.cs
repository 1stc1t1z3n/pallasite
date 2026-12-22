using System.Numerics;
using Pallasite.API.Game;
using Pallasite.API.Game.Types.Entities;
using Pallasite.Core.Utils;
using Pallasite.API.Game.World;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.Commands;

[Command("pull", "All monsters in range will quickly move towards you")]
[Command("pull_monster", "All monsters in range will quickly move towards you")]
public class PullCommand : ICommandHandler
{
    public Task ExecuteAsync(CommandContext context)
    {
        var p = context.Player;
        // S1-60: the monsters' movement is the tick's
        if (p is PlayerEntity player) player.RunOnTheTick(() => Pull(p));
        else Pull(p);
        return Task.CompletedTask;
    }

    private static void Pull(IPlayerEntity p)
    {
        const int MAX_DISTANCE = 3000;
        const int MIN_DISTANCE = 100;
        p.ForEachNearbyEntity(e =>
        {
            if (e.Type == EEntityType.MONSTER)
            {
                var dist = Vector2.Distance(new Vector2(p.PositionX, p.PositionY),
                    new Vector2(e.PositionX, e.PositionY));
                if (dist is > MAX_DISTANCE or < MIN_DISTANCE)
                    return;

                var degree = MathUtils.Rotation(p.PositionX - e.PositionX, p.PositionY - e.PositionY);

                var pos = MathUtils.GetDeltaByDegree(degree);
                var targetX = p.PositionX + pos.X + dist;
                var targetY = p.PositionY + pos.Y + dist;
                // not correct - moves to the wrong side of the player
                // sadly my math skills are too low to implement it correctly
                // good enough for now
                if (e.Map is { } map && !map.IsPositionInside((int)targetX, (int)targetY))
                    return;

                e.Goto((int)targetX, (int)targetY, p.Connection.Server.Clock.Now);
            }
        });
    }
}
