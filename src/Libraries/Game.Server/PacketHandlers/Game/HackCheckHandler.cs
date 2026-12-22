using Pallasite.API.Game.Types;
using Pallasite.API;
using Pallasite.API.PluginTypes;
using Pallasite.API.Packets;

namespace Pallasite.Game.PacketHandlers.Game;

[PacketPhase(EPhase.LOGIN, EPhase.SELECT, EPhase.LOADING, EPhase.GAME)]
public class HackCheckHandler : IGamePacketHandler<HackCheck>
{
    public Task ExecuteAsync(GamePacketContext<HackCheck> ctx, CancellationToken token = default)
        => Task.CompletedTask;
}
