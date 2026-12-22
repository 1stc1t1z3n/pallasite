using Pallasite.Networking;

namespace Pallasite.API.Packets.Guild;

/// <summary>
/// Asks the client to open its window for the name of a new guild (GC 82, an empty packet: only the header). The
/// answer is <see cref="GuildCreateAnswer"/> (CG 81).
/// </summary>
[Packet(0x52, EDirection.OUTGOING)]
[PacketGenerator]
public partial class GuildCreateRequest
{
}
