using Pallasite.API.Game.Types;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.PluginTypes;
using Pallasite.Core.Packets;

namespace Pallasite.Auth.PacketHandlers;

[PacketPhase(EPhase.HANDSHAKE, EPhase.AUTH)]
public class AuthGcHandshakeHandler : IAuthPacketHandler<GcHandshake>
{
    public Task ExecuteAsync(AuthPacketContext<GcHandshake> ctx, CancellationToken token = default)
    {
        ctx.Connection.HandleHandshake(new GcHandshakeData
        {
            Delta = TimeSpan.FromMilliseconds(ctx.Packet.Delta),
            Handshake = ctx.Packet.Handshake,
            Time = TimeSpan.FromMilliseconds(ctx.Packet.Time)
        });
        return Task.CompletedTask;
    }
}
