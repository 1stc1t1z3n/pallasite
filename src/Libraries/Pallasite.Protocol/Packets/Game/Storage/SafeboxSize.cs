using Pallasite.Networking;

namespace Pallasite.API.Packets.Storage;

/// <summary>
/// Matches TPacketGCSafeboxSize (GC 88). 2 bytes: a size the client hands to its window as it is
/// (see docs/design/items/storage.md). Opens the safebox window.
/// </summary>
[Packet(0x58, EDirection.OUTGOING)]
[PacketGenerator]
public partial class SafeboxSize
{
    [Field(0)] public byte WindowSize { get; set; }
}
