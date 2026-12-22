using Pallasite.API.Game.Types.Skills;
using Pallasite.Networking;

namespace Pallasite.API.Packets.Skills;

[Packet(0x70, EDirection.OUTGOING)]
[PacketGenerator]
public partial class ChangeSkillGroup
{
    [Field(0)] public ESkillGroup SkillGroup { get; set; }
}
