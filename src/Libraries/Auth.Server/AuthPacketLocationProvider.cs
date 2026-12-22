using System.Reflection;
using Pallasite.Networking;

namespace Pallasite.Auth;

public class AuthPacketLocationProvider : IPacketLocationProvider
{
    public IReadOnlyCollection<Assembly> GetPacketAssemblies()
    {
        return [typeof(AuthServer).Assembly];
    }

    public IReadOnlyCollection<Type> GetPacketTypes(EDirection direction) => ProtocolPackets.Auth(direction);
}