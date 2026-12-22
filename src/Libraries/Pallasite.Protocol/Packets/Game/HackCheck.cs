using Pallasite.Networking;

namespace Pallasite.API.Packets;

// Client sends HEADER_CG_HACK (0x69) for anti-hack check. Payload: a 256 byte text buffer.
[Packet(0x69, EDirection.INCOMING, Sequence = true)]
[PacketGenerator]
public partial class HackCheck
{
    [Field(0, Length = 255)] public string Message { get; set; } = "";
}
