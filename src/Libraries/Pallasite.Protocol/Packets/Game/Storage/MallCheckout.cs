using Pallasite.API.Game.Types.Items;
using Pallasite.Networking;

namespace Pallasite.API.Packets.Storage;

/// <summary>
/// Matches TPacketCGMallCheckout (CG 69). 6 bytes with the sequence byte: mall slot (1), then the inventory
/// position: window (1), cell (2).
/// </summary>
[Packet(0x45, EDirection.INCOMING, Sequence = true)]
[PacketGenerator]
public partial class MallCheckout
{
    [Field(0)] public byte StoragePosition { get; set; }
    [Field(1)] public WindowType Window { get; set; }
    [Field(2)] public ushort Position { get; set; }
}
