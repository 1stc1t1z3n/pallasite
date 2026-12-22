using Pallasite.Networking;

namespace Pallasite.API.Packets.Party;

/// <summary>
/// Matches TPacketCGPartySetState (CG 75). 8 bytes with the sequence byte: member id (4, the character id of PartyAdd; the property keeps its old name Vid), state (1), flag (1).
/// The leader gives or takes a role of a member. <c>State</c> is the role: 0 none, 1 the leader, 2 attacker, 3 tank, 4 support,
/// 5 skill master, 6 berserker, 7 defender; a member can only be asked for 2 to 7. <c>Flag</c> 1 gives the role, 0 takes it away.
/// To change a role the client sends two packets in order: the old role with 0, then the new one with 1. The same numbers
/// come back in <see cref="PartyUpdate"/>.State (0 for no role). Only the attacker has an effect for now.
/// </summary>
[Packet(0x4B, EDirection.INCOMING, Sequence = true)]
[PacketGenerator]
public partial class PartySetState
{
    [Field(0)] public uint Vid { get; set; }
    [Field(1)] public byte State { get; set; }
    [Field(2)] public byte Flag { get; set; }
}
