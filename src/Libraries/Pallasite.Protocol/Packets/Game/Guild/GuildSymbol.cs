using Pallasite.Networking;

namespace Pallasite.API.Packets.Guild;

/// <summary>A guild's emblem. Header (1), size of the whole packet (2), guild id (4), the image</summary>
[Packet(0x85, EDirection.OUTGOING)]
[PacketGenerator]
public partial class GuildSymbol
{
    [Field(0)] public ushort Size => (ushort)(Data.Length + 7);
    [Field(1)] public uint GuildId { get; set; }
    public byte[] Data { get; set; } = [];
}
