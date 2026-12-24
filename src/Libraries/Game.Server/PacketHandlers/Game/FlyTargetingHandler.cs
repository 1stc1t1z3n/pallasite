using Pallasite.API;
using Pallasite.API.PluginTypes;
using Pallasite.API.Packets;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.PacketHandlers.Game;

public class FlyTargetingHandler(PvpManager pvp) : IGamePacketHandler<FlyTargeting>
{
    public Task ExecuteAsync(GamePacketContext<FlyTargeting> ctx, CancellationToken token = default)
    {
        Apply(ctx.Connection, ctx.Packet, pvp);
        return Task.CompletedTask;
    }

    /// <summary>On the tick once it runs (S1-60, see <see cref="TickPacketHandlers"/>), here otherwise</summary>
    internal static void Apply(IGameConnection connection, FlyTargeting packet, PvpManager pvp)
    {
        (connection.Player as PlayerEntity)?.FlyTarget(packet.TargetVid, packet.X, packet.Y, add: false, pvp);
    }
}
