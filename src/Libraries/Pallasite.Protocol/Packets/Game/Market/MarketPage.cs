using Pallasite.Networking;

namespace Pallasite.API.Packets.Market;

/// <summary>
/// A page of the search or of the own things (0xE2, server to client): header (1), size (2, the whole packet), request (4), kind (1), page (2),
/// pages (2), then at most 25 <see cref="MarketEntry"/> of 84 bytes. Kind 0 listings of the search, 1 own listings, 2 box, 3 own sales.
/// </summary>
[Packet(0xE2, EDirection.OUTGOING)]
[PacketGenerator]
public partial class MarketPage
{
    [Field(0)] public ushort Size => (ushort)(Entries.Length * MarketEntry.Bytes + 12);
    [Field(1)] public uint Request { get; set; }
    [Field(2)] public byte Kind { get; set; }
    [Field(3)] public ushort Page { get; set; }
    [Field(4)] public ushort Pages { get; set; }
    [Field(5)] public MarketEntry[] Entries { get; set; } = [];
}
