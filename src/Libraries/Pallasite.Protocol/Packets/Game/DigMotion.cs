using Pallasite.Networking;

namespace Pallasite.API.Packets;

/// <summary>
/// The strokes of a dig: the client turns the player to the vein and plays the dig <see cref="Count"/> times.
/// The original's <c>TPacketGCDigMotion</c> (header 134 = 0x86, 10 bytes: byte header, uint32 vid of who digs, uint32 vid of the vein, byte count; no padding)
/// </summary>
[Packet(0x86, EDirection.OUTGOING)]
[PacketGenerator]
public partial class DigMotion
{
    [Field(0)] public uint Vid { get; set; }
    [Field(1)] public uint TargetVid { get; set; }
    [Field(2)] public byte Count { get; set; }
}
