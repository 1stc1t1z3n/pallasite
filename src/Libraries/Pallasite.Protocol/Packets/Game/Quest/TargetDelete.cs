using Pallasite.Networking;

namespace Pallasite.API.Packets.Quest;

/// <summary>Matches TPacketGCTargetDelete (GC 124, packed to 1): takes the target and its arrow away</summary>
[Packet(0x7C, EDirection.OUTGOING)]
[PacketGenerator]
public partial class TargetDelete
{
    [Field(0)] public int Id { get; set; }
}
