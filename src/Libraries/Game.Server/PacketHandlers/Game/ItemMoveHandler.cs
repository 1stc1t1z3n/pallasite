using Microsoft.Extensions.Logging;
using Pallasite.API;
using Pallasite.API.Packets;
using Pallasite.API.PluginTypes;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.PacketHandlers.Game;

public class ItemMoveHandler : IGamePacketHandler<ItemMove>
{
    private readonly ILogger<ItemMoveHandler> _logger;

    public ItemMoveHandler(ILogger<ItemMoveHandler> logger)
    {
        _logger = logger;
    }

    public async Task ExecuteAsync(GamePacketContext<ItemMove> ctx, CancellationToken token = default)
    {
        var player = ctx.Connection.Player;
        if (player is null)
        {
            ctx.Connection.Close();
            return;
        }

        _logger.LogDebug("Move item from {FromWindow},{FromPosition} to {ToWindow},{ToPosition}", ctx.Packet.FromWindow,
            ctx.Packet.FromPosition, ctx.Packet.ToWindow, ctx.Packet.ToPosition);

        // Get moved item
        var item = player.GetItem(ctx.Packet.FromWindow, ctx.Packet.FromPosition);
        if (item is null)
        {
            _logger.LogDebug("Moved item not found!");
            return;
        }

        if (player is PlayerEntity worn && !worn.CanUnequip(item))
        {
            return; // the weapon stays on under a weapon costume (F2-05)
        }

        // Check if target space is available
        if (player.IsSpaceAvailable(item, ctx.Packet.ToWindow, ctx.Packet.ToPosition))
        {
            // remove from old space
            player.RemoveItem(item);

            // place item
            await player.SetItemAsync(item, ctx.Packet.ToWindow, ctx.Packet.ToPosition);

            // send item movement to client
            player.SendRemoveItem(ctx.Packet.FromWindow, ctx.Packet.FromPosition);
            player.SendItem(item);
        }
    }
}