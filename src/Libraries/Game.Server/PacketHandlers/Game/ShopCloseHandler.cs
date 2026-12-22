using Pallasite.API;
using Pallasite.API.Packets.Shop;
using Microsoft.Extensions.Options;
using Pallasite.API.PluginTypes;
using Pallasite.Game.Extensions;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.PacketHandlers.Game;

public class ShopCloseHandler : IGamePacketHandler<ShopClose>
{
    public Task ExecuteAsync(GamePacketContext<ShopClose> ctx, CancellationToken token = default)
    {
        var player = ctx.Connection.Player;
        if (player is null)
        {
            ctx.Connection.Close();
            return Task.CompletedTask;
        }

        if (player is PlayerEntity own)
        {
            // the owner closes his shop with it, whatever the pace of opening; a visitor only his window (the answer is
            // the end of the window)
            if (own.OwnShop is { } shop)
            {
                shop.Close(Shops.ShopEndReason.ByOwner);
                return Task.CompletedTask;
            }

            if (own.Visiting is { } stall)
            {
                stall.Leave(own);
                own.Connection.Send(new ShopEnd());
                return Task.CompletedTask;
            }
        }

        player.Shop?.Close(player);

        return Task.CompletedTask;
    }
}
