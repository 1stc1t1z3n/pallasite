using Pallasite.Networking;

namespace Pallasite.API.Packets.Market;

/// <summary>The counts and limits of the window (0xE3, server to client): 46 bytes. Sent when the window opens and after every change.</summary>
[Packet(0xE3, EDirection.OUTGOING)]
[PacketGenerator]
public partial class MarketStatus
{
    [Field(0)] public uint Request { get; set; }
    [Field(1)] public byte Listings { get; set; }
    [Field(2)] public byte MaxListings { get; set; }

    /// <summary>Listings and box together: the "9/40"</summary>
    [Field(3)] public byte Things { get; set; }
    [Field(4)] public byte MaxThings { get; set; }
    [Field(5)] public ushort ListedToday { get; set; }
    [Field(6)] public ushort MaxListedToday { get; set; }
    [Field(7)] public ushort PurchasesLeftToday { get; set; }
    [Field(8)] public ulong YangLeftToday { get; set; }
    [Field(9)] public ulong BoxYang { get; set; }
    [Field(10)] public byte WaitSeconds { get; set; }
    [Field(11)] public byte Enabled { get; set; }
}
