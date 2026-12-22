using Pallasite.API;
using Pallasite.API.Packets;
using Pallasite.API.Packets.Storage;
using Pallasite.API.PluginTypes;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.PacketHandlers.Game;

/// <summary>
/// The safebox packets of the client (S2-60). Each only asks: the item, the cells, the distance and the password state
/// are the server's (<see cref="PlayerUtils.StorageWindow"/>). Nothing is answered to a player with no window open.
/// </summary>
public class StorageHandlers :
    IGamePacketHandler<SafeboxCheckin>,
    IGamePacketHandler<SafeboxCheckout>,
    IGamePacketHandler<SafeboxItemMove>
{
    public Task ExecuteAsync(GamePacketContext<SafeboxCheckin> ctx, CancellationToken token = default)
    {
        return ctx.Connection.Player is PlayerEntity p ? p.Storage.CheckinAsync(p, ctx.Packet) : Task.CompletedTask;
    }

    public Task ExecuteAsync(GamePacketContext<SafeboxCheckout> ctx, CancellationToken token = default)
    {
        return ctx.Connection.Player is PlayerEntity p ? p.Storage.CheckoutAsync(p, ctx.Packet) : Task.CompletedTask;
    }

    public Task ExecuteAsync(GamePacketContext<SafeboxItemMove> ctx, CancellationToken token = default)
    {
        return ctx.Connection.Player is PlayerEntity p ? p.Storage.MoveAsync(p, ctx.Packet) : Task.CompletedTask;
    }
}
