using Pallasite.API.Game.Types.Guild;
using Pallasite.Networking;

namespace Pallasite.API.Packets.Guild;

[Packet(0x50, EDirection.INCOMING, Sequence = true)]
[SubPacket(0x03, 0)]
[PacketGenerator]
public partial class GuildRankChangePacket
{
    public byte Position { get; set; }
    public GuildRankPermissions Permission { get; set; }
}
