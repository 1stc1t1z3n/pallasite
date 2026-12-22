using Pallasite.API.Game.Types.Items;
using Pallasite.Networking;

namespace Pallasite.API.Packets.Storage;

/// <summary>
/// Sent with CG 77; same layout as <see cref="ItemMove"/> (TPacketCGItemMove). 9 bytes with the sequence byte: from
/// (window, cell), to (window, cell), count (1). An item moves inside the safebox; the client sends window 1 for both.
/// </summary>
[Packet(0x4D, EDirection.INCOMING, Sequence = true)]
[PacketGenerator]
public partial class SafeboxItemMove
{
    [Field(0)] public WindowType FromWindow { get; set; }
    [Field(1)] public ushort FromPosition { get; set; }
    [Field(2)] public WindowType ToWindow { get; set; }
    [Field(3)] public ushort ToPosition { get; set; }
    [Field(4)] public byte Count { get; set; }
}
