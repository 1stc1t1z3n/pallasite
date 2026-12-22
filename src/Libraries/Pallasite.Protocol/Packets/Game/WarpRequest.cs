using Pallasite.Networking;

namespace Pallasite.API.Packets;

/// <summary>
/// Matches TPacketCGWarp (CG 65). The header alone: 2 bytes with the sequence byte. The original client has its sender
/// commented out; kept so a client that sends it stays connected.
/// </summary>
[Packet(0x41, EDirection.INCOMING, Sequence = true)]
[PacketGenerator]
public partial class WarpRequest
{
}
