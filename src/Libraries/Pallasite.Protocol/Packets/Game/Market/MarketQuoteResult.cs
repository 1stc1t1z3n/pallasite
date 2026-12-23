using Pallasite.Networking;

namespace Pallasite.API.Packets.Market;

/// <summary>What buying would do (0xE1, server to client): 26 bytes. A price of 0 and Open 0 mean the listing is not on sale.</summary>
[Packet(0xE1, EDirection.OUTGOING)]
[PacketGenerator]
public partial class MarketQuoteResult
{
    [Field(0)] public uint Request { get; set; }
    [Field(1)] public uint Number { get; set; }
    [Field(2)] public uint Price { get; set; }

    /// <summary>The 4 % the seller loses (the buyer pays only the price)</summary>
    [Field(3)] public uint Fee { get; set; }
    [Field(4)] public byte Open { get; set; }

    /// <summary>1: the item would go to the box (no room in the bag)</summary>
    [Field(5)] public byte ToBox { get; set; }

    /// <summary>The usual price of one unit of the item (0: not enough sales to say)</summary>
    [Field(6)] public uint Usual { get; set; }
    [Field(7)] public byte Count { get; set; }
}
