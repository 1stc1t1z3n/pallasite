using Pallasite.Game.Packets.General;
using Pallasite.Networking;

namespace Pallasite.API.Packets.PrivateShop;

/// <summary>
/// One match of <see cref="PrivateShopSearchResult"/>, 76 bytes: the 47 bytes of <see cref="Shop.ShopItem"/>, the seller's name (25
/// bytes) and the shop pid (4). The item fields are fields of this class: the serializer misplaces a string that follows a nested object.
/// </summary>
public class PrivateShopSearchEntry
{
    [Field(0)] public uint ItemId { get; set; }
    [Field(1)] public uint Price { get; set; }
    [Field(2)] public uint Cheque { get; set; }
    [Field(3)] public byte Count { get; set; }

    /// <summary>The slot of the item in that shop (<see cref="MyShopItem.DisplayPosition"/>); the buy packet sends it back</summary>
    [Field(4)] public byte DisplayPosition { get; set; }

    [Field(5, ArrayLength = 3)] public int[] Sockets { get; set; } = new int[3];

    [Field(6, ArrayLength = 7)]
    public ItemBonus[] Bonuses { get; set; } = new ItemBonus[7] { new(), new(), new(), new(), new(), new(), new() };

    [Field(7, Length = 25)] public string Seller { get; set; } = "";
    [Field(8)] public uint ShopPid { get; set; }
}
