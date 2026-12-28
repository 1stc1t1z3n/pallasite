using Pallasite.Networking;

namespace Pallasite.API.Packets.Guild;

/// <summary>
/// A client asks for a guild's emblem, telling what it has: the CRC-32 and the size of its copy. Answered with <see cref="GuildSymbol"/>
/// only when the server's differs
/// </summary>
[Packet(0x71, EDirection.INCOMING)]
[PacketGenerator]
public partial class GuildSymbolRequest
{
    [Field(0)] public uint GuildId { get; set; }
    [Field(1)] public uint Crc { get; set; }
    [Field(2)] public uint Length { get; set; }
}
