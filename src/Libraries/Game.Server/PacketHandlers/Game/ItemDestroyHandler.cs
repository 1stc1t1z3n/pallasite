using Pallasite.API;
using Pallasite.API.PluginTypes;
using Pallasite.API.Packets;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.PacketHandlers.Game;

public class ItemDestroyHandler : IGamePacketHandler<ItemDestroy>
{
    public async Task ExecuteAsync(GamePacketContext<ItemDestroy> ctx, CancellationToken token = default)
    {
        var player = ctx.Connection.Player;
        if (player is null)
        {
            ctx.Connection.Close();
            return;
        }

        if (player is PlayerEntity { OwnShop: not null }) return; // a shop is open: nothing in the bag or on the body moves
        if (player is PlayerEntity quizzed && quizzed.RefuseInQuiz()) return;

        var item = player.GetItem(ctx.Packet.Window, ctx.Packet.Position);
        if (item is null)
        {
            return;
        }

        if (player is PlayerEntity worn && !worn.CanUnequip(item))
        {
            worn.SayWhy(worn.WhyNotTakeOff(item)); // the weapon stays on under a weapon costume (F2-05)
            return;
        }

        // The row first: if the database refuses (dead letter), the item never left the inventory or the client
        await player.DestroyItemAsync(item);
    }
}
