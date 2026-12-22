using Pallasite.API.Game.Types;
using Pallasite.API;
using Pallasite.API.PluginTypes;
using Pallasite.Auth.Packets;

namespace Pallasite.Auth.PacketHandlers;

/// <summary>S2-26: keeps the version for the <see cref="AuthConnection"/>, which checks it before the login</summary>
[PacketPhase(EPhase.AUTH)]
public class ClientVersionHandler : IAuthPacketHandler<ClientVersion>
{
    public Task ExecuteAsync(AuthPacketContext<ClientVersion> ctx, CancellationToken token = default)
    {
        ctx.Connection.ClientVersion = new Version(ctx.Packet.Major, ctx.Packet.Minor, ctx.Packet.Patch);
        return Task.CompletedTask;
    }
}
