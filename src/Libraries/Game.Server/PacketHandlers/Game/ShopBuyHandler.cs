using Pallasite.API;
using Pallasite.API.Packets.Shop;
using Pallasite.API.PluginTypes;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.PacketHandlers.Game;

public class ShopBuyHandler : IGamePacketHandler<ShopBuy>
{
    public async Task ExecuteAsync(GamePacketContext<ShopBuy> ctx, CancellationToken token = default)
    {
        var player = ctx.Connection.Player;
        if (player is null)
        {
            ctx.Connection.Close();

            return;
        }

        if (player is PlayerEntity { Visiting: { } stall } visitor)
        {
            stall.Buy(visitor, ctx.Packet.Position); // a private shop sells its whole stack: the count is not read
            return;
        }

        if (player is PlayerEntity { ClosedShop: not 0 } stale && stale.Visiting is null && player.Shop is null)
        {
            // the window is of a shop that closed (and may have opened again with other prices): never buys
            stale.ClosedShop = 0;
            player.SendText(Texts.PrivateShops.Changed);
            return;
        }

        if (player.Shop is not null)
        {
            await player.Shop.BuyAsync(player, ctx.Packet.Position, ctx.Packet.Count);
        }
    }
}