using Pallasite.API.Game;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.Commands.Guild;

[Command("guild_leave", "Leave your guild")]
[CommandNoPermission]
public class GuildLeaveCommand : ICommandHandler
{
    public async Task ExecuteAsync(CommandContext context)
    {
        if (context.Player is PlayerEntity player) await GuildMembership.LeaveAsync(player);
    }
}
