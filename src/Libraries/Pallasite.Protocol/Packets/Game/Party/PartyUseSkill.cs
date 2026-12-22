using Pallasite.Networking;

namespace Pallasite.API.Packets.Party;

/// <summary>
/// Matches TPacketCGPartyUseSkill (CG 76). 7 bytes with the sequence byte: skill index (1), target vid (4).
/// </summary>
[Packet(0x4C, EDirection.INCOMING, Sequence = true)]
[PacketGenerator]
public partial class PartyUseSkill
{
    [Field(0)] public byte SkillIndex { get; set; }
    [Field(1)] public uint TargetVid { get; set; }
}
