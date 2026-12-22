using Pallasite.Networking;

namespace Pallasite.API.Packets.Shop;

/// <summary>
/// Matches TPacketGCShop (GC 38), sub header 12. 4 bytes: the buyer lacks cheques.
/// </summary>
[Packet(0x26, EDirection.OUTGOING)]
[SubPacket(0x0C, 1)]
[PacketGenerator]
public partial class ShopNotEnoughCheque
{
    [Field(0)] public ushort Size => (ushort)GetSize();
}
