using Pallasite.Networking;

namespace Pallasite.API.Packets.Friends;

/// <summary>
/// Matches TPacketCGMessenger (CG 67), sub header 0. 7 bytes with the sequence byte: the vid of the player (4).
/// </summary>
[Packet(0x43, EDirection.INCOMING, Sequence = true)]
[SubPacket(0x00, 0)]
[PacketGenerator]
public partial class MessengerAddByVid
{
    [Field(0)] public uint Vid { get; set; }
}
