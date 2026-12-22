using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Packets.QuickBar;
using Pallasite.API.PluginTypes;

namespace Pallasite.Game.PacketHandlers.Game;

public class QuickBarAddHandler : IGamePacketHandler<QuickBarAdd>
{
    public Task ExecuteAsync(GamePacketContext<QuickBarAdd> ctx, CancellationToken token = default)
    {
        var player = ctx.Connection.Player;
        if (player is null)
        {
            ctx.Connection.Close();
            return Task.CompletedTask;
        }

        player.QuickSlotBar.Add(ctx.Packet.Position,
            new QuickSlotData { Position = ctx.Packet.Slot.Position, Type = ctx.Packet.Slot.Type });
        return Task.CompletedTask;
    }
}
