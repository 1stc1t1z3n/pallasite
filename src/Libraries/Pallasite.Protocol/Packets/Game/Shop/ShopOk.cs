using Pallasite.Networking;

namespace Pallasite.API.Packets.Shop;

/// <summary>
/// Matches TPacketGCShop (GC 38), sub header 4. 4 bytes: the purchase went through.
/// </summary>
[Packet(0x26, EDirection.OUTGOING)]
[SubPacket(0x04, 1)]
[PacketGenerator]
public partial class ShopOk
{
    [Field(0)] public ushort Size => (ushort)GetSize();
}
