using Pallasite.Networking;

namespace Pallasite.API.Packets.Friends;

/// <summary>
/// Matches TPacketCGMessenger (CG 67), sub header 1. 27 bytes with the sequence byte: the name (24 bytes, zero padded).
/// </summary>
[Packet(0x43, EDirection.INCOMING, Sequence = true)]
[SubPacket(0x01, 0)]
[PacketGenerator]
public partial class MessengerAddByName
{
    [Field(0, Length = 24)] public string Name { get; set; } = "";
}
