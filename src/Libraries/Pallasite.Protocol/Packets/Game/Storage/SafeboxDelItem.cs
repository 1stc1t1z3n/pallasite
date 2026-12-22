using Pallasite.Networking;

namespace Pallasite.API.Packets.Storage;

/// <summary>
/// Matches TPacketGCItemDel as sent for the safebox (GC 86). 2 bytes: the slot that is now empty.
/// </summary>
[Packet(0x56, EDirection.OUTGOING)]
[PacketGenerator]
public partial class SafeboxDelItem
{
    [Field(0)] public byte Position { get; set; }
}
