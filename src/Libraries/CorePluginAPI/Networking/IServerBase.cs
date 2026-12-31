using System.Net;
using Pallasite.API.Core.Timekeeping;
using Pallasite.Networking;

namespace Pallasite.API;

public interface IServerBase
{
    void RemoveConnection(IConnection connection);
    Task CallListenerAsync(IConnection connection, IPacketSerializable packet);
    ServerClock Clock { get; }
    IPAddress IpAddress { get; }
    IPAddress AdvertisedIpAddress { get; }
    ushort Port { get; }

    /// <summary>
    /// Completes once the port accepts connections (the game server only after the world is loaded). A signal for
    /// tools and tests that start a server, so they do not depend on the text of a log line.
    /// </summary>
    Task Listening { get; }
    void CallConnectionListener(IConnection connection);
}
