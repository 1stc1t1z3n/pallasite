using Pallasite.Networking;

namespace Pallasite.API.Packets.Market;

/// <summary>
/// The answer to every request, refusals included (0xE0, server to client, no sequence byte): 12 bytes. <c>Code</c> is a
/// <see cref="MarketCode"/> the window recognises; <c>Ok</c> is 1 when the action was done. The same text goes to the chat for old windows.
/// </summary>
[Packet(0xE0, EDirection.OUTGOING)]
[PacketGenerator]
public partial class MarketReply
{
    [Field(0)] public uint Request { get; set; }
    [Field(1)] public ushort Code { get; set; }
    [Field(2)] public byte Ok { get; set; }

    /// <summary>The number of the listing the action made or touched (0 when none)</summary>
    [Field(3)] public uint Number { get; set; }
}
