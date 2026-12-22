using Pallasite.Networking;

namespace Pallasite.API.Packets.Storage;

/// <summary>
/// Matches TPacketGCSafeboxMoneyChange (GC 84). 5 bytes, no sequence byte: the yang in the safebox now.
/// </summary>
[Packet(0x54, EDirection.OUTGOING)]
[PacketGenerator]
public partial class SafeboxMoneyChange
{
    [Field(0)] public uint Money { get; set; }
}
