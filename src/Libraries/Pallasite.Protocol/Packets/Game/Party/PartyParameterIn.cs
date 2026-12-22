using Pallasite.Networking;

namespace Pallasite.API.Packets.Party;

[Packet(0x4E, EDirection.INCOMING, Sequence = true)]
[PacketGenerator]
public partial class PartyParameterIn
{
    [Field(0)] public byte DistributeMode { get; set; }
}
