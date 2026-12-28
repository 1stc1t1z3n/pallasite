using Pallasite.API;
using Pallasite.API.Packets;
using Pallasite.API.PluginTypes;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.PacketHandlers.Game;

public class ItemPickupHandler : IGamePacketHandler<ItemPickup>
{
    public async Task ExecuteAsync(GamePacketContext<ItemPickup> ctx, CancellationToken token = default)
    {
        var player = ctx.Connection.Player;
        if (player is null)
        {
            ctx.Connection.Close();
            return;
        }

        if ((player as PlayerEntity)?.RefuseWatching() == true) return;

        var entity = player.Map?.GetEntity(ctx.Packet.Vid);
        if (entity is not GroundItem groundItem)
        {
            // we can only pick up ground items
            return;
        }

        await player.PickupAsync(groundItem);
    }
}