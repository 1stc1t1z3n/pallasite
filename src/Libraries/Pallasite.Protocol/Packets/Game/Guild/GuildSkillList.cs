using Pallasite.Networking;

namespace Pallasite.API.Packets.Guild;

/// <summary>
/// The guild's skills, points and spirit (GC 75, sub header 12; struct TPacketGCGuild with this body). 21 bytes: header, size (2), sub header,
/// the points free (1), the levels of 12 skill places (12 bytes; the place is the skill id - 151, so 152 to 157 are places 1 to 6 and the others are 0),
/// the spirit now (2) and the most it can hold (2). A spirit above 65535 is sent as 65535.
/// </summary>
[Packet(0x4B, EDirection.OUTGOING)]
[SubPacket(0x0C, 1)]
[PacketGenerator]
public partial class GuildSkillList
{
    public const int Places = 12;

    [Field(0)] public ushort Size => (ushort)GetSize();
    [Field(1)] public byte Points { get; set; }
    [Field(2, ArrayLength = 12)] public byte[] Levels { get; set; } = new byte[12];
    [Field(3)] public ushort Spirit { get; set; }
    [Field(4)] public ushort SpiritMax { get; set; }
}
