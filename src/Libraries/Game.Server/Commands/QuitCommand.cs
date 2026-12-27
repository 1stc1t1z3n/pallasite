using Pallasite.API.Game;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.World;
using Pallasite.Game.World.Entities;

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

    public Task ExecuteAsync(CommandContext context)
    {
        context.Player.SendText(Texts.Commands.Quitting);
        return context.Player is PlayerEntity player ? player.AskToLeaveAsync(() => QuitAsync(player)) : QuitAsync(context.Player);
    }

    private async Task QuitAsync(IPlayerEntity player)
    {
        if (player.Connection is GameConnection game) game.LeftOnPurpose = true; // its place in a full channel is not kept
        player.SendChatCommand("quit");
        await _world.DespawnPlayerAsync(player);
        player.Disconnect();
    }
}
