namespace Pallasite.API.Packets.Market;

/// <summary>
/// The code of a <see cref="MarketReply"/>: what the window recognises, so it does not read chat lines. Numbers are never changed or reused;
/// new ones are added at the end. Codes below 100 are successes.
/// </summary>
public enum MarketCode : ushort
{
    None = 0,

    Listed = 1,
    Withdrawn = 2,
    WithdrawnToBox = 3,
    Bought = 4,
    BoughtToBox = 5,
    CollectedItems = 6,
    CollectedYang = 7,

    /// <summary>The answer to a request that only reads (open, quote, search, own)</summary>
    Done = 8,

    Closed = 100,
    Level = 101,
    Dead = 102,
    Duel = 103,
    Fight = 104,
    WindowOpen = 105,
    Busy = 106,
    TooFast = 107,
    DayLimit = 108,
    YangLimit = 109,
    NotOnSale = 110,
    PriceChanged = 111,
    NoYang = 112,
    TooLate = 113,
    BoxFull = 114,
    BadItem = 115,
    BadPrice = 116,
    BadDays = 117,
    TooManyListings = 118,
    NothingToCollect = 119,
    NotYours = 120,
    NoSpace = 121,
    Failed = 122,
    BadRequest = 123,

    /// <summary>The listing is the buyer's own (the account's): nobody buys what is theirs</summary>
    OwnListing = 124,

    /// <summary>The character holds all the yang it may: what waits in the box stays there</summary>
    PurseFull = 125,
}
