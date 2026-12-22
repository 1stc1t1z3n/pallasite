using Pallasite.Networking;

namespace Pallasite.API.Packets.Shop;

/// <summary>
/// Matches TPacketGCShop (GC 38), sub header 13. 4 bytes: the buyer lacks yang and cheques.
/// </summary>
[Packet(0x26, EDirection.OUTGOING)]
[SubPacket(0x0D, 1)]
[PacketGenerator]
public partial class ShopNotEnoughMoneyCheque
{
    [Field(0)] public ushort Size => (ushort)GetSize();
}
