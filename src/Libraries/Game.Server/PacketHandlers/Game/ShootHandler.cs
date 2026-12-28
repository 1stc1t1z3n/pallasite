using Pallasite.API;
using Pallasite.API.PluginTypes;
using Pallasite.API.Packets;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.PacketHandlers.Game;

public class ShootHandler : IGamePacketHandler<Shoot>
{
    private readonly PvpManager _pvp;

    public ShootHandler(PvpManager pvp)
    {
        _pvp = pvp;
    }

    public Task ExecuteAsync(GamePacketContext<Shoot> ctx, CancellationToken token = default)
    {
        Apply(ctx.Connection, ctx.Packet, _pvp);
        return Task.CompletedTask;
    }

    /// <summary>On the tick once it runs (S1-60, see <see cref="TickPacketHandlers"/>), here otherwise</summary>
    internal static void Apply(IGameConnection connection, Shoot packet, PvpManager pvp)
    {
        if (connection.Player is PlayerEntity { OwnShop: null } player && !player.RefuseWatching()) player.Shoot(packet.Type, pvp); // a shop is open: no fighting
    }
}
