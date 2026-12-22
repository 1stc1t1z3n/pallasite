using Pallasite.Networking;

namespace Pallasite.API.Packets.Shop;

/// <summary>
/// Matches TPacketGCShop (GC 38), sub header 8. 4 bytes: the slot does not exist.
/// </summary>
[Packet(0x26, EDirection.OUTGOING)]
[SubPacket(0x08, 1)]
[PacketGenerator]
public partial class ShopInvalidPos
{
    [Field(0)] public ushort Size => (ushort)GetSize();
}
