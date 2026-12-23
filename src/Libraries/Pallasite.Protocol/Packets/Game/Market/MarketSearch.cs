using Pallasite.Networking;

namespace Pallasite.API.Packets.Market;

/// <summary>
/// The search, a page at a time (25 entries). 48 bytes with the sequence byte: request (4), page (2), job (1, 255 any), type (1, 255 any),
/// subtype (1, 255 any; a subtype with no type is a bad request), level min and max (1 each), price min and max (4 each), name (25, the beginning of it). Answered by <see cref="MarketPage"/>.
/// </summary>
[Packet(0xE2, EDirection.INCOMING, Sequence = true)]
[PacketGenerator]
public partial class MarketSearch
{
    [Field(0)] public uint Request { get; set; }
    [Field(1)] public ushort Page { get; set; }
    [Field(2)] public byte Job { get; set; } = 255;
    [Field(3)] public byte ItemType { get; set; } = 255;
    [Field(4)] public byte ItemSubtype { get; set; } = 255;
    [Field(5)] public byte MinLevel { get; set; }
    [Field(6)] public byte MaxLevel { get; set; } = 255;
    [Field(7)] public uint MinPrice { get; set; }
    [Field(8)] public uint MaxPrice { get; set; } = uint.MaxValue;
    [Field(9, Length = 25)] public string ItemName { get; set; } = "";
}
