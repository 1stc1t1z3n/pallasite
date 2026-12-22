using Pallasite.Networking;

namespace Pallasite.API.Packets.Shop;

/// <summary>
/// Matches TPacketGCShop (GC 38), sub header 3. 8 bytes: the yang the owner holds (4).
/// </summary>
[Packet(0x26, EDirection.OUTGOING)]
[SubPacket(0x03, 1)]
[PacketGenerator]
public partial class ShopUpdatePrice
{
    [Field(0)] public ushort Size => (ushort)GetSize();
    [Field(1)] public int Gold { get; set; }
}
