using Pallasite.Networking;

namespace Pallasite.API.Packets.Storage;

/// <summary>
/// Matches TPacketGCItemDel as sent for the item shop storage (GC 129). 2 bytes: the slot that is now empty.
/// </summary>
[Packet(0x81, EDirection.OUTGOING)]
[PacketGenerator]
public partial class MallDelItem
{
    [Field(0)] public byte Position { get; set; }
}
