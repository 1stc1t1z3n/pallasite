using Pallasite.Networking;

namespace Pallasite.API.Packets.Party;

[Packet(0x50, EDirection.OUTGOING)]
[PacketGenerator]
public partial class PartyRemove
{
    [Field(0)] public uint Pid { get; set; }
}
