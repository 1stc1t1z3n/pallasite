using Pallasite.API;
using Pallasite.API.Game.Types;
using Pallasite.API.Packets;
using Pallasite.API.PluginTypes;

namespace Pallasite.Game.PacketHandlers;

[PacketPhase(EPhase.HANDSHAKE, EPhase.LOGIN)]
public class StateCheckPacketHandler : IGamePacketHandler<StateCheckPacket>
{
    public Task ExecuteAsync(GamePacketContext<StateCheckPacket> ctx, CancellationToken token = default)
    {
        ctx.Connection.Send(new ServerStatusPacket
        {
            Statuses =
            [
                new ServerStatus
                {
                    Port = (short)ctx.Connection.Server.Port,
                    Status = EServerStatus.ONLINE
                }
            ],
            IsSuccess = 1
        });
        return Task.CompletedTask;
    }
}