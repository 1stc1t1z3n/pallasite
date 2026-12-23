using Pallasite.Networking;

namespace Pallasite.API.Packets.Market;

/// <summary>
/// The market window asks for an action (ours: the original client has no market packet; 0xE0 to 0xE4 are headers it neither sends nor
/// receives). 18 bytes with the sequence byte: header (1), request (4), kind (1), number (4), price (4), cell (2), days (1), sequence (1).
/// Kinds: see <see cref="MarketActKind"/>. Every request is answered with one <see cref="MarketReply"/> carrying the same request number.
/// </summary>
[Packet(0xE0, EDirection.INCOMING, Sequence = true)]
[PacketGenerator]
public partial class MarketAct
{
    [Field(0)] public uint Request { get; set; }
    [Field(1)] public byte Kind { get; set; }

    /// <summary>The number of a listing (withdraw, buy, collect one thing; 0 collects all the things)</summary>
    [Field(2)] public uint Number { get; set; }

    /// <summary>Selling: the price of the stack. Buying: the price the window showed (the server refuses another)</summary>
    [Field(3)] public uint Price { get; set; }

    /// <summary>Selling: the cell of the inventory</summary>
    [Field(4)] public ushort Cell { get; set; }

    /// <summary>Selling: 1 or 3 days (24 or 72 hours)</summary>
    [Field(5)] public byte Days { get; set; }
}

/// <summary>What a <see cref="MarketAct"/> asks for</summary>
public enum MarketActKind : byte
{
    Sell = 0,
    Withdraw = 1,
    Buy = 2,

    /// <summary>The things of the box: one by its number, or all with number 0. Never the yang.</summary>
    CollectItems = 3,

    /// <summary>The yang of the box alone</summary>
    CollectYang = 4,
}
