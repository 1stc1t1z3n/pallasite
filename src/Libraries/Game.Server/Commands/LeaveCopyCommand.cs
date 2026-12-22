using Pallasite.API.Game;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.Commands;

[Command("leave_copy", "Leaves the copy of a map (dungeon) you are in, to its exit")]
public class LeaveCopyCommand : ICommandHandler
{
    public Task ExecuteAsync(CommandContext context)
    {
        if (context.Player is not PlayerEntity player || !player.LeaveCopy()) context.Player.SendText(Texts.Dungeons.NotInACopy);
        return Task.CompletedTask;
    }
}
