using Pallasite.Networking;

namespace Pallasite.API.Packets.Finder;

/// <summary>What a <see cref="PartyFinderAct"/> does. <see cref="Number"/> is a listing (ask) or an ask (accept, refuse; 0 refuses all)</summary>
public enum FinderActKind : byte
{
    List = 0,
    Stop = 1,
    Ask = 2,
    Withdraw = 3,
    Accept = 4,
    Refuse = 5,
    HideName = 6,
    ShowName = 7,
}

/// <summary>
/// Party finder: an action of the window. A packet of this server: the original client has no struct for it (no TPacketCG... matches), and never
/// sends it. 13 bytes with the sequence byte: request (4), kind (1), number (4), target (2).
/// </summary>
[Packet(0xE9, EDirection.INCOMING, Sequence = true)]
[PacketGenerator]
public partial class PartyFinderAct
{
    [Field(0)] public uint Request { get; set; }
    [Field(1)] public FinderActKind Kind { get; set; }
    [Field(2)] public uint Number { get; set; }
    [Field(3)] public ushort Target { get; set; }
}
