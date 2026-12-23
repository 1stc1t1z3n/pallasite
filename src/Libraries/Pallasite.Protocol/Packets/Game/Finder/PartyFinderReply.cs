using Pallasite.Networking;

namespace Pallasite.API.Packets.Finder;

/// <summary>
/// Party finder: the answer to an action or to a request that was refused. A packet of this server: the original client has no struct for it (no
/// TPacketGC... matches), and never gets it. 12 bytes, no sequence byte: request (4; 0: an ask of this player ended, and why), code (2, the
/// <c>FinderCode</c>: below 100 done, 100 closed), ok (1), number (4; the listing or the ask the action made).
/// </summary>
[Packet(0xE8, EDirection.OUTGOING)]
[PacketGenerator]
public partial class PartyFinderReply
{
    [Field(0)] public uint Request { get; set; }
    [Field(1)] public ushort Code { get; set; }
    [Field(2)] public byte Ok { get; set; }
    [Field(3)] public uint Number { get; set; }
}
