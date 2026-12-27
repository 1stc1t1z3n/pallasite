using Microsoft.Extensions.Options;
using Pallasite.API;
using Pallasite.API.Packets.PrivateShop;
using Pallasite.API.PluginTypes;
using Pallasite.Game.Extensions;
using Pallasite.Game.Shops;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.PacketHandlers.Game;

/// <summary>Open a private shop (S2-62). Runs on the tick; the rules are in <see cref="PrivateShop.TryOpen"/></summary>
public class MyShopHandler(IOptions<GameOptions> options) : IGamePacketHandler<MyShopBuild>
{
    public Task ExecuteAsync(GamePacketContext<MyShopBuild> ctx, CancellationToken token = default)
    {
        if (ctx.Connection.Player is not PlayerEntity player)
        {
            ctx.Connection.Close();
            return Task.CompletedTask;
        }

        // the original closes the open shop when the window sends a new one; closing is never limited by the pace
        if (player.OwnShop is { } open)
        {
            open.Close(ShopEndReason.ByOwner);
            return Task.CompletedTask;
        }

        if (player.RefuseInQuiz()) return Task.CompletedTask;

        if (player.IsPolymorphed)
        {
            player.SendText(Texts.Polymorph.NotNow); // he does not sit down to sell in a form
            return Task.CompletedTask;
        }

        var shops = options.Value.PrivateShops;
        if (!player.OpenPace.Allow(player.Time, shops.OpensPerMinute))
        {
            player.SendText(Texts.PrivateShops.TooFast);
            return Task.CompletedTask;
        }

        PrivateShop.TryOpen(player, ctx.Packet, shops);
        return Task.CompletedTask;
    }
}
