using Pallasite.Networking;

namespace Pallasite.API.Packets;

[Packet(0xCE, EDirection.INCOMING)]
[PacketGenerator]
public partial class StateCheckPacket
{
}
