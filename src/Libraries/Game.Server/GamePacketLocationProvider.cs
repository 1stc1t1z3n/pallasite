using System.Reflection;
using Pallasite.Networking;

namespace Pallasite.Game;

public class GamePacketLocationProvider : IPacketLocationProvider
{
    public IReadOnlyCollection<Assembly> GetPacketAssemblies()
    {
        return [typeof(GameServer).Assembly];
    }

    public IReadOnlyCollection<Type> GetPacketTypes(EDirection direction) => ProtocolPackets.Game(direction);
}