using Pallasite.Networking;

namespace Pallasite.API.Packets.PrivateShop;

/// <summary>
/// Matches TPacketGCPrivateShopSearchOpen (GC 217). The header alone: 1 byte. Opens the search window.
/// </summary>
[Packet(0xD9, EDirection.OUTGOING)]
[PacketGenerator]
public partial class PrivateShopSearchOpen
{
}
