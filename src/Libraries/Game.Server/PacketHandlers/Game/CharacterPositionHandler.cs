using Pallasite.API;
using Pallasite.API.PluginTypes;
using Pallasite.API.Packets;

namespace Pallasite.Game.PacketHandlers.Game;

public class CharacterPositionHandler : IGamePacketHandler<CharacterPosition>
{
    public Task ExecuteAsync(GamePacketContext<CharacterPosition> ctx, CancellationToken token = default)
        => Task.CompletedTask;
}
