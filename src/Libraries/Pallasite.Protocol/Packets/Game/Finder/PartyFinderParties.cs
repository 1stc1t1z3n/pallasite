using Pallasite.Networking;

namespace Pallasite.API.Packets.Finder;

/// <summary>
/// Party finder: the listed parties of a target, as the kingdom of who asks sees them. A packet of this server: the original client has no struct
/// for it (no TPacketGC... matches), and never gets it. Header (1), size (2, the whole packet), request (4), target (2), page (1), pages (1), then
/// 221 byte entries, 10 a page.
/// </summary>
[Packet(0xEA, EDirection.OUTGOING)]
[PacketGenerator]
public partial class PartyFinderParties
{
    public const int PerPage = 10;

    [Field(0)] public ushort Size => (ushort)(11 + 221 * Entries.Length);
    [Field(1)] public uint Request { get; set; }
    [Field(2)] public ushort Target { get; set; }
    /// <summary>0 to <see cref="Pages"/> - 1</summary>
    [Field(3)] public byte Page { get; set; }
    [Field(4)] public byte Pages { get; set; }
    [Field(5)] public FinderPartyEntry[] Entries { get; set; } = [];
}

/// <summary>A listed party, 221 bytes: its number (4), how many are offline (1), and 8 members of 27 bytes, the leader first</summary>
public class FinderPartyEntry
{
    [Field(0)] public uint Number { get; set; }
    [Field(1)] public byte Offline { get; set; }
    [Field(2, ArrayLength = 8)] public FinderMember[] Members { get; set; } = new FinderMember[8];

    public FinderPartyEntry()
    {
        for (var i = 0; i < Members.Length; i++) Members[i] = new FinderMember();
    }
}

/// <summary>A member of a listed party, 27 bytes. The name is empty when it is hidden; class and level 0: no line</summary>
public class FinderMember
{
    [Field(0, Length = 25)] public string Name { get; set; } = "";
    [Field(1)] public byte Class { get; set; }
    [Field(2)] public byte Level { get; set; }
}
