using Pallasite.Networking;

namespace Pallasite.API.Packets;

/// <summary>The server's time, in seconds since 1970 (UTC): the client's clock for what has a date</summary>
[Packet(0x6a, EDirection.OUTGOING)]
[PacketGenerator]
public partial class GameTime
{
    [Field(0)] public uint Time { get; set; }
}
