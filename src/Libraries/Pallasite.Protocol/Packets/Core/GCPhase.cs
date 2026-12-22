using Pallasite.API.Game.Types;
using Pallasite.Networking;

namespace Pallasite.Core.Packets;

[Packet(0xfd, EDirection.OUTGOING)]
[PacketGenerator]
public partial class GcPhase
{
    [Field(0)] public EPhase Phase { get; set; }
}
