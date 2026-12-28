using Pallasite.API.Game;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.Commands;

[Command("invisible", "Watch without being seen (again to end it)")]
public class InvisibleCommand : ICommandHandler
{
    public Task ExecuteAsync(CommandContext context)
    {
        (context.Player as PlayerEntity)?.ToggleWatching();
        return Task.CompletedTask;
    }
}
