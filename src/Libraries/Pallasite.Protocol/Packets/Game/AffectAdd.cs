using Pallasite.Networking;

namespace Pallasite.API.Packets;

// TPacketGCAffectAdd: header + the affect element
// TPacketAffectElement: type (4), apply point (1), apply value (4), flag (4), duration (4), SP cost (4)
[Packet(0x7E, EDirection.OUTGOING)]
[PacketGenerator]
public partial class AffectAdd
{
    [Field(0)] public uint Type { get; set; }
    [Field(1)] public byte PointApplyOn { get; set; }
    [Field(2)] public int ApplyValue { get; set; }
    [Field(3)] public uint Flag { get; set; }
    [Field(4)] public int Duration { get; set; }
    [Field(5)] public int SpCost { get; set; }
}
