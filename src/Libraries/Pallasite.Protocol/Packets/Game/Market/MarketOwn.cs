using Pallasite.Networking;

namespace Pallasite.API.Packets.Market;

/// <summary>The asker's own things, as a <see cref="MarketPage"/>: kind 0 the listings, 1 the box, 2 the sales of the last days (only the asker's own rows). 7 bytes with the sequence byte.</summary>
[Packet(0xE3, EDirection.INCOMING, Sequence = true)]
[PacketGenerator]
public partial class MarketOwn
{
    [Field(0)] public uint Request { get; set; }
    [Field(1)] public byte Kind { get; set; }
}
