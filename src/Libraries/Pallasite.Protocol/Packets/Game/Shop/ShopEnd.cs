using Pallasite.Networking;

namespace Pallasite.API.Packets.Shop;

/// <summary>
/// Matches TPacketGCShop (GC 38), sub header 1. 4 bytes: the shop window closes.
/// </summary>
[Packet(0x26, EDirection.OUTGOING)]
[SubPacket(0x01, 1)]
[PacketGenerator]
public partial class ShopEnd
{
    [Field(0)] public ushort Size => (ushort)GetSize();
}
