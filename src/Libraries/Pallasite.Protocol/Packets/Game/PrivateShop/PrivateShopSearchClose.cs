using Pallasite.Networking;

namespace Pallasite.API.Packets.PrivateShop;

/// <summary>
/// Matches TPacketCGPrivateShopSearchClose (CG 217). The header alone: 2 bytes with the sequence byte.
/// </summary>
[Packet(0xD9, EDirection.INCOMING, Sequence = true)]
[PacketGenerator]
public partial class PrivateShopSearchClose
{
}
