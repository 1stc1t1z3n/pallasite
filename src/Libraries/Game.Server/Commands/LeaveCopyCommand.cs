using Microsoft.Extensions.Options;
using Pallasite.API.Game;
using Pallasite.Game.Extensions;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.Commands;

[Command("leave_copy", "Leaves the copy of a map (dungeon) you are in, to its exit")]
[CommandNoPermission]
public class LeaveCopyCommand(IOptions<GameOptions> options) : ICommandHandler
{
    public Task ExecuteAsync(CommandContext context)
    {
        if (context.Player is not PlayerEntity player || !player.LeaveByWill(options.Value.Dungeons.FightSeconds)) context.Player.SendText(Texts.Dungeons.NotInACopy);
        return Task.CompletedTask;
    }
}
