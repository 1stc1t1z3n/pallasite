using Pallasite.API.Game.Types;
using Pallasite.Networking;

namespace Pallasite.API.Packets;

[Packet(0x5a, EDirection.INCOMING | EDirection.OUTGOING, Sequence = true)]
[PacketGenerator]
public partial class Empire
{
    [Field(0)] public EEmpire EmpireId { get; set; }
}
