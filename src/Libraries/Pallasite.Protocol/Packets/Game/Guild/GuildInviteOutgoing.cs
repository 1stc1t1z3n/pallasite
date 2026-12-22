using Pallasite.API.Game.Guild;
using Pallasite.Networking;

namespace Pallasite.API.Packets.Guild;

[Packet(0x4B, EDirection.OUTGOING)]
[SubPacket(0xE, 1)]
[PacketGenerator]
public partial class GuildInviteOutgoing
{
    [Field(0)] public ushort Size => (ushort)GetSize(); // the whole packet, as the client splits the stream by it

    [Field(1)] public uint GuildId { get; set; }

    [Field(2, Length = GuildConstants.NAME_MAX_LENGTH + 1)]
    public string GuildName { get; set; } = "";
}
