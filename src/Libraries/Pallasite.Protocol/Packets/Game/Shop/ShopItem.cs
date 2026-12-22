using Pallasite.Game.Packets.General;
using Pallasite.Networking;

namespace Pallasite.API.Packets.Shop;

public class ShopItem
{
    [Field(0)] public uint ItemId { get; set; }

    // 4 bytes: the client has the full yang option off, so a shop item is 47 bytes
    [Field(1)] public uint Price { get; set; }

    // the client's cheque option adds a 4 byte cheque between price and count
    [Field(2)] public uint Cheque { get; set; }

    [Field(3)] public byte Count { get; set; }

    [Field(4)] public byte Position { get; set; }

    [Field(5, ArrayLength = 3)] public int[] Sockets { get; set; } = new int[3];

    [Field(6, ArrayLength = 7)] public ItemBonus[] Bonuses { get; set; } = new ItemBonus[7];
}
