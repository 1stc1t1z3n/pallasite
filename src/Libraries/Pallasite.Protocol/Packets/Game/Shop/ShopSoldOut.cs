using Pallasite.Networking;

namespace Pallasite.API.Packets.Shop;

/// <summary>
/// Matches TPacketGCShop (GC 38), sub header 6. 4 bytes: the slot is empty.
/// </summary>
[Packet(0x26, EDirection.OUTGOING)]
[SubPacket(0x06, 1)]
[PacketGenerator]
public partial class ShopSoldOut
{
    [Field(0)] public ushort Size => (ushort)GetSize();
}
