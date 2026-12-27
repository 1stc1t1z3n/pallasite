using Pallasite.API.Game;
using Pallasite.API.Game.Types;
using Pallasite.Extensions;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.World;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.Commands;

[Command("logout", "Logout from the game")]
[CommandNoPermission]
public class LogoutCommand : ICommandHandler
{
    private readonly IWorld _world;

    public LogoutCommand(IWorld world)
    {
        _world = world;
    }

    public Task ExecuteAsync(CommandContext context)
    {
        context.Player.SendText(Texts.Commands.LoggingOut);
        return context.Player is PlayerEntity player ? player.AskToLeaveAsync(() => LogOutAsync(player)) : LogOutAsync(context.Player);
    }

    private async Task LogOutAsync(IPlayerEntity player)
    {
        if (player.Connection is GameConnection game) game.LeftOnPurpose = true; // its place in a full channel is not kept
        await _world.DespawnPlayerAsync(player);
        // the word that the log out is done, which a lost connection never carries; it is written before the socket closes
        player.Connection.SetPhase(EPhase.UNKNOWN);
        // the close ends the session: it frees the account key only while the key is this session's
        player.Disconnect();
    }
}
