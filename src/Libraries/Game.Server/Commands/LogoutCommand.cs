using Pallasite.API.Game;
using Pallasite.API.Game.World;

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

    public async Task ExecuteAsync(CommandContext context)
    {
        context.Player.SendText(Texts.Commands.LoggingOut);
        if (context.Player.Connection is GameConnection game) game.LeftOnPurpose = true; // its place in a full channel is not kept
        await _world.DespawnPlayerAsync(context.Player);
        // the close ends the session: it frees the account key only while the key is this session's
        context.Player.Disconnect();
    }
}