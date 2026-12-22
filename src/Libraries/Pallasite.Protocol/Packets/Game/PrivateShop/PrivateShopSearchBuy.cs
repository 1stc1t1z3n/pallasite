using Pallasite.Networking;

namespace Pallasite.API.Packets.PrivateShop;

/// <summary>
/// Matches TPacketCGPrivateShopSearchBuyItem (CG 218). 7 bytes with the sequence byte: display position (1), shop pid (4).
/// </summary>
[Packet(0xDA, EDirection.INCOMING, Sequence = true)]
[PacketGenerator]
public partial class PrivateShopSearchBuy
{
    [Field(0)] public byte Position { get; set; }
    [Field(1)] public uint ShopPid { get; set; }
}
