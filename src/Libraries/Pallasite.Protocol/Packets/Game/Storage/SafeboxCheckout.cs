using Pallasite.API.Game.Types.Items;
using Pallasite.Networking;

namespace Pallasite.API.Packets.Storage;

/// <summary>
/// Matches TPacketCGSafeboxCheckout (CG 71). 6 bytes with the sequence byte: safebox slot (1), then the inventory
/// position: window (1), cell (2).
/// </summary>
[Packet(0x47, EDirection.INCOMING, Sequence = true)]
[PacketGenerator]
public partial class SafeboxCheckout
{
    [Field(0)] public byte StoragePosition { get; set; }
    [Field(1)] public WindowType Window { get; set; }
    [Field(2)] public ushort Position { get; set; }
}
