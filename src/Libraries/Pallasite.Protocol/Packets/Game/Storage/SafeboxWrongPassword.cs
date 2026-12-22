using Pallasite.Networking;

namespace Pallasite.API.Packets.Storage;

/// <summary>
/// Matches TPacketGCSafeboxWrongPassword (GC 87). The header alone: 1 byte.
/// </summary>
[Packet(0x57, EDirection.OUTGOING)]
[PacketGenerator]
public partial class SafeboxWrongPassword
{
}
