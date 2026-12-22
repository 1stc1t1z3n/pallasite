using Pallasite.Networking;

namespace Pallasite.API.Packets.Party;

/// <summary>
/// Matches TPacketCGPartySetState (CG 75). 8 bytes with the sequence byte: member vid (4), state (1), flag (1).
/// The leader gives or takes a role of a member.
/// </summary>
[Packet(0x4B, EDirection.INCOMING, Sequence = true)]
[PacketGenerator]
public partial class PartySetState
{
    [Field(0)] public uint Vid { get; set; }
    [Field(1)] public byte State { get; set; }
    [Field(2)] public byte Flag { get; set; }
}
