using Pallasite.Networking;

namespace Pallasite.API.Packets.Guild;

/// <summary>
/// TPacketGCGuild with GUILD_SUBHEADER_GC_ADD (4): header, size (2), subheader (1), then the player id (4)
/// (packed). Like every guild packet the subheader comes after the 2 byte size, and a server packet has no sequence byte.
/// </summary>
[Packet(0x4B, EDirection.OUTGOING)]
[SubPacket(0x04, 1)]
[PacketGenerator]
public partial class GuildMemberAddPacket
{
    [Field(0)] public ushort Size => (ushort)GetSize(); // the whole packet, as the client splits the stream by it
    [Field(1)] public uint PlayerId { get; set; }
}
