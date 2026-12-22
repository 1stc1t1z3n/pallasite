using Pallasite.Networking;

namespace Pallasite.API.Packets.Guild;

/// <summary>
/// A member's rank changed (GC 75, sub header 11). 9 bytes: size (2), sub header, the member's character id (4), the new rank (1).
/// The layout follows the other fixed guild packets of this header; it is the one thing the real client has to confirm.
/// </summary>
[Packet(0x4B, EDirection.OUTGOING)]
[SubPacket(0x0B, 1)]
[PacketGenerator]
public partial class GuildMemberGradePacket
{
    [Field(0)] public ushort Size => (ushort)GetSize();
    [Field(1)] public uint PlayerId { get; set; }
    [Field(2)] public byte Grade { get; set; }
}
