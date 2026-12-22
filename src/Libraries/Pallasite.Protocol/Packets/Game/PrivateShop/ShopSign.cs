using Pallasite.Networking;

namespace Pallasite.API.Packets.PrivateShop;

/// <summary>
/// Matches TPacketGCShopSign (GC 39). 38 bytes, no sequence byte: vid (4), sign (33 bytes). An empty sign takes it down.
/// </summary>
[Packet(0x27, EDirection.OUTGOING)]
[PacketGenerator]
public partial class ShopSign
{
    [Field(0)] public uint Vid { get; set; }
    [Field(1, Length = 33)] public string Sign { get; set; } = "";
}
