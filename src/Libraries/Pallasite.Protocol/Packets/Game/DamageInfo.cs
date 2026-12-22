using Pallasite.API.Game.Types.Combat;
using Pallasite.Networking;

namespace Pallasite.API.Packets;

[Packet(0x87, EDirection.OUTGOING)]
[PacketGenerator]
public partial class DamageInfo
{
    [Field(0)] public uint Vid { get; set; }
    [Field(1)] public EDamageFlags DamageFlags { get; set; }
    [Field(2)] public int Damage { get; set; }
}
