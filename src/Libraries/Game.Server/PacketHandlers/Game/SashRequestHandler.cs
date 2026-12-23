using Pallasite.API;
using Pallasite.API.Packets.Sash;
using Pallasite.API.PluginTypes;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.PacketHandlers.Game;

/// <summary>The sash window (F2-04): the rules live in <see cref="PlayerUtils.SashWindow"/></summary>
public class SashRequestHandler : IGamePacketHandler<SashRequest>
{
    public async Task ExecuteAsync(GamePacketContext<SashRequest> ctx, CancellationToken token = default)
    {
        if (ctx.Connection.Player is not PlayerEntity player)
        {
            ctx.Connection.Close();
            return;
        }

        var packet = ctx.Packet;
        if (player.IsPolymorphed && packet.Action != SashAction.Close)
        {
            player.SendText(Texts.Polymorph.NotNow);
            return;
        }

        switch (packet.Action)
        {
            case SashAction.Close:
                player.SashWindow.Close(player);
                break;
            case SashAction.Add:
                player.SashWindow.Add(player, packet.ItemWindow, packet.ItemCell, packet.Slot);
                break;
            case SashAction.Remove:
                player.SashWindow.Remove(player, packet.Slot);
                break;
            case SashAction.Refine:
                await player.SashWindow.RefineAsync(player);
                break;
        }
    }
}
