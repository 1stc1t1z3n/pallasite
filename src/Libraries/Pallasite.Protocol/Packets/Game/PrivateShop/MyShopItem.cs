using Pallasite.API.Game.Types.Items;
using Pallasite.Networking;

namespace Pallasite.API.Packets.PrivateShop;

/// <summary>
/// One item of <see cref="MyShopBuild"/>, 17 bytes: item id (4), count (1), window (1), cell (2), price (4), cheque (4),
/// display position (1).
/// </summary>
public class MyShopItem
{
    [Field(0)] public uint ItemId { get; set; }
    [Field(1)] public byte Count { get; set; }
    /// <summary>The window and the slot of the item in the seller's inventory</summary>
    [Field(2)] public WindowType Window { get; set; }
    [Field(3)] public ushort Position { get; set; }
    [Field(4)] public uint Price { get; set; }
    [Field(5)] public uint Cheque { get; set; }
    /// <summary>The slot of the item in the shop window (0 to 39)</summary>
    [Field(6)] public byte DisplayPosition { get; set; }
}
