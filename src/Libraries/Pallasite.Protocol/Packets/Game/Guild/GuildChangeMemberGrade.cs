using Pallasite.Networking;

namespace Pallasite.API.Packets.Guild;

/// <summary>
/// Matches TPacketCGGuild (CG 80), sub header 8. 8 bytes with the sequence byte: player id (4), grade (1).
/// </summary>
[Packet(0x50, EDirection.INCOMING, Sequence = true)]
[SubPacket(0x08, 0)]
[PacketGenerator]
public partial class GuildChangeMemberGrade
{
    [Field(0)] public uint PlayerId { get; set; }
    [Field(1)] public byte Grade { get; set; }
}
