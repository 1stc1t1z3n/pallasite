using Pallasite.Networking;

namespace Pallasite.API.Packets;

[Packet(0x0B, EDirection.OUTGOING)]
[PacketGenerator]
public partial class DeleteCharacterFail
{
}
