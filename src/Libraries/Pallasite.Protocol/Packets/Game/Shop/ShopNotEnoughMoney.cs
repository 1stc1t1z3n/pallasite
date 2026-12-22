using Pallasite.Networking;

namespace Pallasite.API.Packets.Shop;

/// <summary>
/// TPacketGCShop with SHOP_SUBHEADER_GC_NOT_ENOUGH_MONEY: header, size (2), subheader (1); 4 bytes, packed;
/// the subheader comes after the size
/// </summary>
[Packet(0x26, EDirection.OUTGOING)]
[SubPacket(0x05, 1)]
[PacketGenerator]
public partial class ShopNotEnoughMoney
{
    [Field(0)] public ushort Size => (ushort)GetSize();
}
