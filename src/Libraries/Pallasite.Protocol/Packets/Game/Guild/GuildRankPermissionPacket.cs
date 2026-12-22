using Pallasite.API.Game.Types.Guild;
using Pallasite.Networking;

namespace Pallasite.API.Packets.Guild;

[Packet(0x4B, EDirection.OUTGOING)]
[SubPacket(0x07, 1)]
[PacketGenerator]
public partial class GuildRankPermissionPacket
{
    [Field(0)] public ushort Size => (ushort)GetSize(); // the whole packet, as the client splits the stream by it
    [Field(1)] public byte Position { get; set; }
    [Field(2)] public GuildRankPermissions Permissions { get; set; }
}
