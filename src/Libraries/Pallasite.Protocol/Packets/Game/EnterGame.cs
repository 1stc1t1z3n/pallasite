using Pallasite.Networking;

namespace Pallasite.API.Packets;

[Packet(0x0a, EDirection.INCOMING, Sequence = true)]
[PacketGenerator]
public partial class EnterGame
{
}
