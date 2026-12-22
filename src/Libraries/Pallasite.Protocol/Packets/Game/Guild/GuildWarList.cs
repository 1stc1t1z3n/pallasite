using Pallasite.Networking;

namespace Pallasite.API.Packets.Guild;

/// <summary>Two guilds that are at war with each other</summary>
public class GuildWarPair
{
    [Field(0)] public uint First { get; set; }
    [Field(1)] public uint Second { get; set; }
}

/// <summary>
/// The pairs of guilds at war (GC 75, sub header 17); every player gets them so the names of the two guilds show as
/// enemies. 4 bytes of header, then 8 bytes a pair.
/// </summary>
[Packet(0x4B, EDirection.OUTGOING)]
[SubPacket(0x11, 1)]
[PacketGenerator]
public partial class GuildWarList
{
    // the whole packet: header (1), size (2), sub header (1), 8 bytes a pair
    [Field(0)] public ushort Size => (ushort)(4 + 8 * Pairs.Length);
    [Field(1)] public GuildWarPair[] Pairs { get; set; } = [];
}

/// <summary>The pairs that stop being enemies (GC 75, sub header 18); same layout as <see cref="GuildWarList"/></summary>
[Packet(0x4B, EDirection.OUTGOING)]
[SubPacket(0x12, 1)]
[PacketGenerator]
public partial class GuildWarEndList
{
    // the whole packet: header (1), size (2), sub header (1), 8 bytes a pair
    [Field(0)] public ushort Size => (ushort)(4 + 8 * Pairs.Length);
    [Field(1)] public GuildWarPair[] Pairs { get; set; } = [];
}
