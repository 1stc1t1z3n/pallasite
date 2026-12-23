using Pallasite.Networking;

namespace Pallasite.API.Packets.Finder;

/// <summary>
/// Party finder: the listing of the player's party, who is in it, and (for the leader) who asks; and the ask the player has open. A packet of this
/// server: the original client has no struct for it (no TPacketGC... matches), and never gets it. Header (1), size (2, the whole packet), request
/// (4), listing (4; 0: not listed), target (2), the listing of the player's own open ask (4; 0: none), then 32 byte entries.
/// </summary>
[Packet(0xEC, EDirection.OUTGOING)]
[PacketGenerator]
public partial class PartyFinderMine
{
    [Field(0)] public ushort Size => (ushort)(17 + 32 * Entries.Length);
    [Field(1)] public uint Request { get; set; }
    [Field(2)] public uint Listing { get; set; }
    [Field(3)] public ushort Target { get; set; }
    [Field(4)] public uint OwnAsk { get; set; }
    [Field(5)] public FinderMineEntry[] Entries { get; set; } = [];
}

/// <summary>An entry of <see cref="PartyFinderMine"/>, 32 bytes. <see cref="Kind"/>: 0 leader, 1 member, 2 asks to join, 3 member with the name hidden. The number is the ask's, 0 for a member</summary>
public class FinderMineEntry
{
    [Field(0)] public byte Kind { get; set; }
    [Field(1)] public uint Number { get; set; }
    [Field(2, Length = 25)] public string Name { get; set; } = "";
    [Field(3)] public byte Class { get; set; }
    [Field(4)] public byte Level { get; set; }
}
