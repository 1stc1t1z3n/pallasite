using Pallasite.API.Game.Types.Combat;
using Pallasite.Networking;

namespace Pallasite.API.Packets;

/// <summary>
/// TPacketGCSpecialEffect (GC 114), 6 bytes, packed: header, the effect (1), the vid it plays on (4). Sent when a hit
/// lands as a critical or a penetration (S2-37), when life or spirit is given back at once, when a horse is fed and when the lovers' amulet is put on.
/// </summary>
[Packet(0x72, EDirection.OUTGOING)]
[PacketGenerator]
public partial class SpecialEffect
{
    [Field(0)] public ESpecialEffect Effect { get; set; }
    [Field(1)] public uint Vid { get; set; }
}
