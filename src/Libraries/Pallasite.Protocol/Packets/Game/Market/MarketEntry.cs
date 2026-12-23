using Pallasite.Networking;

namespace Pallasite.API.Packets.Market;

/// <summary>One line of a <see cref="MarketPage"/>, 84 bytes</summary>
public class MarketEntry
{
    /// <summary>The size of one entry on the wire: 4+4+1+4+4+4+4+1 + 25 + 12 + 7*3</summary>
    public const int Bytes = 84;

    [Field(0)] public uint Number { get; set; }
    [Field(1)] public uint ItemId { get; set; }
    [Field(2)] public byte Count { get; set; }
    [Field(3)] public uint Price { get; set; }

    /// <summary>Price of one unit (a listing); the fee of the sale (a sale)</summary>
    [Field(4)] public uint Unit { get; set; }
    [Field(5)] public uint Usual { get; set; }

    /// <summary>Listing: seconds left. Box: 0. Sale: seconds ago.</summary>
    [Field(6)] public uint Seconds { get; set; }

    /// <summary>Sale: bit 0 set when the asker bought it. Box: the reason (1 ended, 2 withdrawn, 3 taken down, 4 bought).</summary>
    [Field(7)] public byte Flags { get; set; }
    [Field(8, Length = 25)] public string Seller { get; set; } = "";
    [Field(9, ArrayLength = 3)] public int[] Sockets { get; set; } = new int[3];

    [Field(10, ArrayLength = 7)]
    public Pallasite.Game.Packets.General.ItemBonus[] Bonuses { get; set; } = new Pallasite.Game.Packets.General.ItemBonus[7] { new(), new(), new(), new(), new(), new(), new() };
}
