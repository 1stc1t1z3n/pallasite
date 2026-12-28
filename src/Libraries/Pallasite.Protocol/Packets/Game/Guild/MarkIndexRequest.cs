using Pallasite.Networking;

namespace Pallasite.API.Packets.Guild;

/// <summary>Which mark each guild has. Always answered with <see cref="MarkIndex"/></summary>
[Packet(0x68, EDirection.INCOMING)]
[PacketGenerator]
public partial class MarkIndexRequest
{
}
