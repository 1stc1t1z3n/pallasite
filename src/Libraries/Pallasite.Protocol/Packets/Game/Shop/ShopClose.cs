using Pallasite.Networking;

namespace Pallasite.API.Packets.Shop;

[Packet(0x32, EDirection.INCOMING, Sequence = true)]
[SubPacket(0x00, 0)]
[PacketGenerator]
public partial class ShopClose
{
}
