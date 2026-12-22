using Pallasite.API.Game;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.Commands;

[Command("forgetme", "Clears aggro from all monsters targeting you")]
public class ForgetMeCommand : ICommandHandler
{
    public Task ExecuteAsync(CommandContext context)
    {
        context.Player.ForEachNearbyEntity(e =>
        {
            if (e is MonsterEntity mob && mob.Target == context.Player)
            {
                mob.Target = null;
            }
        });
        return Task.CompletedTask;
    }
}
