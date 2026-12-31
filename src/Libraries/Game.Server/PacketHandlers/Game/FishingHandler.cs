using Pallasite.API;
using Pallasite.API.Packets;
using Pallasite.API.PluginTypes;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.PacketHandlers.Game;

/// <summary>
/// CG 82 (HEADER_CG_FISHING, no named struct: one byte, the rotation in steps of 5 degrees). With no line out it is a cast in that direction; with
/// one out it is the pull (or the end of a cast that has had no bite). Everything is decided by the server (docs/design/items/fishing.md).
/// </summary>
internal class FishingHandler(Fishing.FishingService fishing) : IGamePacketHandler<FishingAction>
{
    public async Task ExecuteAsync(GamePacketContext<FishingAction> ctx, CancellationToken token = default)
    {
        if (ctx.Connection.Player is not PlayerEntity player)
        {
            ctx.Connection.Close();
            return;
        }

        await fishing.OnPacketAsync(player, ctx.Packet.Rotation);
    }
}
