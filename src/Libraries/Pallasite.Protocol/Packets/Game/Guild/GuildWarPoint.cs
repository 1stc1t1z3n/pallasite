using Pallasite.Networking;

namespace Pallasite.API.Packets.Guild;

/// <summary>
/// The war point packet (GC 75, sub header 19). 16 bytes: size (2), sub header, the guild that gained (4), the other
/// guild (4), the new total of the guild that gained (4, signed).
/// </summary>
[Packet(0x4B, EDirection.OUTGOING)]
[SubPacket(0x13, 1)]
[PacketGenerator]
public partial class GuildWarPoint
{
    [Field(0)] public ushort Size => (ushort)GetSize();
    [Field(1)] public uint Gaining { get; set; }
    [Field(2)] public uint Other { get; set; }
    [Field(3)] public int Points { get; set; }
}
