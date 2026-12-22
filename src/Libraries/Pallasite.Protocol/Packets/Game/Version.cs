using Pallasite.Networking;

namespace Pallasite.API.Packets;

[Packet(0xf1, EDirection.INCOMING, Sequence = true)]
[PacketGenerator]
public partial class Version
{
    [Field(0, Length = 33)] public string ExecutableName { get; set; } = "";
    [Field(1, Length = 33)] public string Timestamp { get; set; } = "";
}
