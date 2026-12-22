using Pallasite.Networking;

namespace Pallasite.API.Packets.Shop;

/// <summary>
/// Matches TPacketCGShop (CG 50), sub header 2. 4 bytes with the sequence byte: slot (1). Sells the whole stack;
/// <see cref="ShopSell"/> (sub header 3) has a count.
/// </summary>
[Packet(0x32, EDirection.INCOMING, Sequence = true)]
[SubPacket(0x02, 0)]
[PacketGenerator]
public partial class ShopSellOne
{
    [Field(0)] public byte Position { get; set; }
}
