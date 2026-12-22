using Pallasite.API.Game;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.Commands;

[Command("weak", "Sets health of nearby monsters to 1")]
[Command("weaken", "Sets health of nearby monsters to 1")]
public class WeakenCommand : ICommandHandler
{
    public Task ExecuteAsync(CommandContext context)
    {
        context.Player.ForEachNearbyEntity(e =>
        {
            if (e is MonsterEntity)
            {
                e.Health = 1;
            }
        });

        return Task.CompletedTask;
    }
}
