using Pallasite.Networking;

namespace Pallasite.API.Packets.Storage;

/// <summary>
/// Matches TPacketGCMallOpen (GC 122). 2 bytes: a size the client hands to its window as it is. Opens the storage window.
/// </summary>
[Packet(0x7A, EDirection.OUTGOING)]
[PacketGenerator]
public partial class MallOpen
{
    [Field(0)] public byte WindowSize { get; set; }
}
