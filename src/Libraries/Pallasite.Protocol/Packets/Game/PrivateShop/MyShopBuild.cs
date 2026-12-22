using Pallasite.Networking;

namespace Pallasite.API.Packets.PrivateShop;

/// <summary>
/// Matches TPacketCGMyShop (CG 55). 36 bytes, then the items, then the sequence byte: sign (33 bytes), item count (1), offline
/// days (1), then count x 17 bytes (<see cref="MyShopItem"/>). There is no size field: the count says how long the packet is.
/// The shop window has 40 slots (<see cref="MaxItems"/>); a count above that is read, then refused by the handler.
/// </summary>
[Packet(0x37, EDirection.INCOMING, Sequence = true)]
[PacketGenerator]
public partial class MyShopBuild
{
    public const int MaxItems = 40;

    [Field(0, Length = 33)] public string Sign { get; set; } = "";
    [Field(1, IsCount = true)] public byte Count => (byte)Items.Length;
    [Field(2)] public byte Days { get; set; }
    [Field(3)] public MyShopItem[] Items { get; set; } = [];
}
