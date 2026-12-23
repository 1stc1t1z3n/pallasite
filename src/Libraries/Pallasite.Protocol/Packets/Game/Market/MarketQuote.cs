using Pallasite.Networking;

namespace Pallasite.API.Packets.Market;

/// <summary>Asks what buying a listing would do, without a hold: answered by <see cref="MarketQuoteResult"/>. 10 bytes with the sequence byte.</summary>
[Packet(0xE1, EDirection.INCOMING, Sequence = true)]
[PacketGenerator]
public partial class MarketQuote
{
    [Field(0)] public uint Request { get; set; }
    [Field(1)] public uint Number { get; set; }
}
