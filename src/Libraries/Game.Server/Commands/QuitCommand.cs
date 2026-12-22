using Pallasite.API.Game;
using Pallasite.API.Game.World;

namespace Pallasite.Game.Commands;

[Command("quit", "Quit the game")]
[CommandNoPermission]
public class QuitCommand : ICommandHandler
{
    private readonly IWorld _world;

    public QuitCommand(IWorld world)
    {
        _world = world;
    }

    public async Task ExecuteAsync(CommandContext context)
    {
        context.Player.SendText(Texts.Commands.Quitting);
        if (context.Player.Connection is GameConnection game) game.LeftOnPurpose = true; // its place in a full channel is not kept
        context.Player.SendChatCommand("quit");
        await _world.DespawnPlayerAsync(context.Player);
        context.Player.Disconnect();
    }
}