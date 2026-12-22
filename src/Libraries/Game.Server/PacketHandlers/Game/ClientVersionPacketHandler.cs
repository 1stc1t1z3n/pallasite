using Pallasite.API.Game.Types;
using Microsoft.Extensions.Logging;
using Pallasite.API;
using Pallasite.API.PluginTypes;
using Version = Pallasite.API.Packets.Version;

namespace Pallasite.Game.PacketHandlers.Game;

[PacketPhase(EPhase.LOGIN, EPhase.SELECT, EPhase.LOADING, EPhase.GAME)]
public class ClientVersionPacketHandler : IGamePacketHandler<Version>
{
    private readonly ILogger<ClientVersionPacketHandler> _logger;

    public ClientVersionPacketHandler(ILogger<ClientVersionPacketHandler> logger)
    {
        _logger = logger;
    }

    public Task ExecuteAsync(GamePacketContext<Version> ctx, CancellationToken token = default)
    {
        _logger.LogInformation("Received client version: {Name} {Timestamp}", ctx.Packet.ExecutableName,
            ctx.Packet.Timestamp);

        return Task.CompletedTask;
    }
}
