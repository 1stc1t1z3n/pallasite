using System.Reflection;
using Pallasite.Networking;

namespace Pallasite.Game;

internal sealed class GamePacketLocationProvider(Features.FeatureHost? features = null) : IPacketLocationProvider
{
    public IReadOnlyCollection<Assembly> GetPacketAssemblies()
    {
        return [typeof(GameServer).Assembly];
    }

    public IReadOnlyCollection<Type> GetFeatureHandlers() => features?.PacketHandlers ?? [];

    public IReadOnlyCollection<Type> GetPacketTypes(EDirection direction) => ProtocolPackets.Game(direction);
}