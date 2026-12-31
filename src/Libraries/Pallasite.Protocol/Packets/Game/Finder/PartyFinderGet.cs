using Pallasite.Networking;

namespace Pallasite.API.Packets.Finder;

/// <summary>What a <see cref="PartyFinderGet"/> asks for</summary>
public enum FinderGetKind : byte
{
    Open = 0,
    Parties = 1,
    Drops = 2,
    MyParty = 3,
}

/// <summary>
/// Party finder (docs/design/social/party-finder.md, section 6): a request of the window. A packet of this server: the original client has no struct for it
/// (no TPacketCG... matches), and never sends it. 10 bytes with the sequence byte: request (4), kind (1), target (2), page (1).
/// </summary>
[Packet(0xE8, EDirection.INCOMING, Sequence = true)]
[PacketGenerator]
public partial class PartyFinderGet
{
    [Field(0)] public uint Request { get; set; }
    [Field(1)] public FinderGetKind Kind { get; set; }
    [Field(2)] public ushort Target { get; set; }
    [Field(3)] public byte Page { get; set; }
}
