using Pallasite.Networking;

namespace Pallasite.API.Packets.Guild;

/// <summary>
/// Matches TPacketCGGuild (CG 80), sub header 9. 11 bytes with the sequence byte: skill id (4), target vid (4).
/// </summary>
[Packet(0x50, EDirection.INCOMING, Sequence = true)]
[SubPacket(0x09, 0)]
[PacketGenerator]
public partial class GuildUseSkill
{
    [Field(0)] public uint SkillId { get; set; }
    [Field(1)] public uint TargetVid { get; set; }
}
