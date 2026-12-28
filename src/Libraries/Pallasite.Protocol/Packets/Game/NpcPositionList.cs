using Pallasite.Networking;

namespace Pallasite.API.Packets;

/// <summary>One mark of <see cref="NpcPositionList"/>, 34 bytes: the type is the entity's (1 an NPC, 3 a portal to another map, 9 one inside the map)</summary>
public class NpcPosition
{
    [Field(0)] public byte Type { get; set; }
    [Field(1, Length = 25)] public string Name { get; set; } = "";

    /// <summary>In centimetres from the corner of the map</summary>
    [Field(2)] public int X { get; set; }

    [Field(3)] public int Y { get; set; }
}

/// <summary>The marks of the big map (TPacketGCNPCPosition, GC 115): header, total size, number of entries, 34 bytes an entry</summary>
[Packet(0x73, EDirection.OUTGOING)]
[PacketGenerator]
public partial class NpcPositionList
{
    // the whole packet: header (1), size (2), number (2), 34 bytes an entry
    [Field(0)] public ushort Size => (ushort)(5 + 34 * Entries.Length);
    [Field(1)] public ushort Count => (ushort)Entries.Length;
    [Field(2)] public NpcPosition[] Entries { get; set; } = [];
}
