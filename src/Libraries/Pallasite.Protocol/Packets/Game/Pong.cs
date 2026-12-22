using Pallasite.Networking;

namespace Pallasite.API.Packets;

[Packet(0xFE, EDirection.INCOMING)]
[PacketGenerator]
public partial class Pong
{
}
