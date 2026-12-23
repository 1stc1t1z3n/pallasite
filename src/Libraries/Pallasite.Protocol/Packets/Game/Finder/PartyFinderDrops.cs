using Pallasite.Networking;

namespace Pallasite.API.Packets.Finder;

/// <summary>
/// Party finder: what a target drops, at the level of who asks. A packet of this server: the original client has no struct for it (no
/// TPacketGC... matches), and never gets it. Header (1), size (2, the whole packet), request (4), target (2), version (4; 0), the level of who asks
/// (1), part (1), parts (1), then 18 byte rows, 200 a packet.
/// </summary>
[Packet(0xEB, EDirection.OUTGOING)]
[PacketGenerator]
public partial class PartyFinderDrops
{
    public const int MaxRows = 200;

    [Field(0)] public ushort Size => (ushort)(16 + 18 * Rows.Length);
    [Field(1)] public uint Request { get; set; }
    [Field(2)] public ushort Target { get; set; }
    [Field(3)] public uint Version { get; set; }
    [Field(4)] public byte Level { get; set; }
    /// <summary>0 to <see cref="Parts"/> - 1</summary>
    [Field(5)] public byte Part { get; set; }
    [Field(6)] public byte Parts { get; set; }
    [Field(7)] public FinderDropEntry[] Rows { get; set; } = [];
}

/// <summary>A row of <see cref="PartyFinderDrops"/>, 18 bytes. <see cref="Chance"/> is in millionths of 1 %</summary>
public class FinderDropEntry
{
    /// <summary>0: the prize of a dungeon</summary>
    [Field(0)] public uint Monster { get; set; }
    [Field(1)] public uint Item { get; set; }
    [Field(2)] public uint Count { get; set; }
    [Field(3)] public uint Chance { get; set; }
    [Field(4)] public byte Rule { get; set; }
    [Field(5)] public byte FromLevel { get; set; }
}
