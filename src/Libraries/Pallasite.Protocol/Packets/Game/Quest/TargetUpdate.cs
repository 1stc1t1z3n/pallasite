using Pallasite.Networking;

namespace Pallasite.API.Packets.Quest;

/// <summary>
/// Matches TPacketGCTargetUpdate (GC 123, packed to 1): the position of a place target, which makes the client draw its arrow.
/// The coordinates are the world's, as in the other packets (confirmed against the original).
/// The last byte is reserved, 0 for a quest's arrow; the packet is 14 bytes.
/// </summary>
[Packet(0x7B, EDirection.OUTGOING)]
[PacketGenerator]
public partial class TargetUpdate
{
    [Field(0)] public int Id { get; set; }
    [Field(1)] public int X { get; set; }
    [Field(2)] public int Y { get; set; }
    [Field(3)] public byte ShopSearch { get; set; }
}
