using Pallasite.API.Packets.Shop;
using Pallasite.Networking;

namespace Pallasite.API.Packets.Shop;

/// <summary>
/// Matches TPacketGCShop (GC 38), sub header 2. 52 bytes: slot (1), then the 47-byte item as <see cref="ShopItem"/>.
/// The slot now holds this item (an empty one when it sold out).
/// </summary>
[Packet(0x26, EDirection.OUTGOING)]
[SubPacket(0x02, 1)]
[PacketGenerator]
public partial class ShopUpdateItem
{
    [Field(0)] public ushort Size => (ushort)GetSize();
    [Field(1)] public byte Position { get; set; }
    [Field(2)] public ShopItem Item { get; set; } = new();
}
