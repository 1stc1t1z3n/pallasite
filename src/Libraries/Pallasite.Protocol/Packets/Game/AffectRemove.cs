using Pallasite.Networking;

namespace Pallasite.API.Packets;

// TPacketGCAffectRemove: header, type (4), apply point (1)
[Packet(0x7F, EDirection.OUTGOING)]
[PacketGenerator]
public partial class AffectRemove
{
    [Field(0)] public uint Type { get; set; }
    [Field(1)] public byte ApplyOn { get; set; }
}
