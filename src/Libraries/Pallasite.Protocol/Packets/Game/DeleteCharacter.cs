using Pallasite.Networking;

namespace Pallasite.API.Packets;

[Packet(0x05, EDirection.INCOMING, Sequence = true)]
[PacketGenerator]
public partial class DeleteCharacter : ISensitivePacket
{
    [Field(0)] public byte Slot { get; set; }

    [Field(1, Length = 8)] public string Code { get; set; } = "";
}
