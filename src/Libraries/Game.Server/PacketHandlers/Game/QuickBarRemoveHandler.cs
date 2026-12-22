using Pallasite.API;
using Pallasite.API.Packets.QuickBar;
using Pallasite.API.PluginTypes;

namespace Pallasite.Game.PacketHandlers.Game;

public class QuickBarRemoveHandler : IGamePacketHandler<QuickBarRemove>
{
    public Task ExecuteAsync(GamePacketContext<QuickBarRemove> ctx, CancellationToken token = default)
    {
        var player = ctx.Connection.Player;
        if (player is null)
        {
            ctx.Connection.Close();
            return Task.CompletedTask;
        }

        player.QuickSlotBar.Remove(ctx.Packet.Position);
        return Task.CompletedTask;
    }
}
