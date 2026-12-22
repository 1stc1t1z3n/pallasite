using Pallasite.Networking;

namespace Pallasite.API.Packets.Friends;

/// <summary>
/// Matches TPacketCGMessenger (CG 67), sub header 2. 27 bytes with the sequence byte: the friend's name (24 bytes).
/// </summary>
[Packet(0x43, EDirection.INCOMING, Sequence = true)]
[SubPacket(0x02, 0)]
[PacketGenerator]
public partial class MessengerRemove
{
    [Field(0, Length = 24)] public string Name { get; set; } = "";
}
