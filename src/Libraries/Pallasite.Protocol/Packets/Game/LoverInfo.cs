using Pallasite.Networking;

namespace Pallasite.API.Packets;

/// <summary>
/// TPacketGCLoverInfo (GC 131), 27 bytes, packed: header, the partner's name (25: 24 characters and an end byte), the love points (1). Sent to a married
/// character at login, at the wedding and when the partner changes.
/// </summary>
[Packet(0x83, EDirection.OUTGOING)]
[PacketGenerator]
public partial class LoverInfo
{
    [Field(0, Length = 25)] public string Name { get; set; } = "";
    [Field(1)] public byte Points { get; set; }
}
