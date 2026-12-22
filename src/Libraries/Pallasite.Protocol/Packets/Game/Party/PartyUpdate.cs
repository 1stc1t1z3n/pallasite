using Pallasite.Networking;

namespace Pallasite.API.Packets.Party;

// TPacketGCPartyUpdate: player id (4), state (1), HP percent (1), 7 affects (2 each). State is the member's role, as in PartySetState (0 for none)
[Packet(0x4F, EDirection.OUTGOING)]
[PacketGenerator]
public partial class PartyUpdate
{
    [Field(0)] public uint Pid { get; set; }
    [Field(1)] public byte State { get; set; }
    [Field(2)] public byte PercentHp { get; set; }
    [Field(3, ArrayLength = 7)] public short[] Affects { get; set; } = new short[7];
}
