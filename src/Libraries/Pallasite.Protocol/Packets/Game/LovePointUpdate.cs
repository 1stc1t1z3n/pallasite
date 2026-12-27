using Pallasite.Networking;

namespace Pallasite.API.Packets;

/// <summary>TPacketGCLovePointUpdate (GC 132), 2 bytes: header, the love points (1). Sent only when the shown number changes</summary>
[Packet(0x84, EDirection.OUTGOING)]
[PacketGenerator]
public partial class LovePointUpdate
{
    [Field(0)] public byte Points { get; set; }
}
