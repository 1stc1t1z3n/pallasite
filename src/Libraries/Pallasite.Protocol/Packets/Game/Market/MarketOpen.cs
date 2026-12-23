using Pallasite.Networking;

namespace Pallasite.API.Packets.Market;

/// <summary>The window opened: answered by a <see cref="MarketStatus"/>. 6 bytes with the sequence byte.</summary>
[Packet(0xE4, EDirection.INCOMING, Sequence = true)]
[PacketGenerator]
public partial class MarketOpen
{
    [Field(0)] public uint Request { get; set; }
}
