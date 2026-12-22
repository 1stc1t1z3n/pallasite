using Pallasite.Networking;

namespace Pallasite.API.Packets.PrivateShop;

/// <summary>
/// Matches TPacketGCPrivateShopSearch (GC 216). Header (1), size (2, the whole packet), then 76-byte
/// <see cref="PrivateShopSearchEntry"/> items. No sequence byte (server to client).
/// </summary>
[Packet(0xD8, EDirection.OUTGOING)]
[PacketGenerator]
public partial class PrivateShopSearchResult
{
    [Field(0)] public ushort Size => (ushort)(Entries.Length * 76 + 3);
    [Field(1)] public PrivateShopSearchEntry[] Entries { get; set; } = [];
}
