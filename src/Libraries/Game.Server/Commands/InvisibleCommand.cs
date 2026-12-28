using Pallasite.API.Game;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.Commands;

[Command("invisible", "Watch without being seen (again to end it)")]
public class InvisibleCommand : ICommandHandler
{
    public Task ExecuteAsync(CommandContext context)
    {
        if ((context.Player as PlayerEntity)?.ToggleWatching() is { } done) GmCommandChange.Note(done);
        return Task.CompletedTask;
    }
}
