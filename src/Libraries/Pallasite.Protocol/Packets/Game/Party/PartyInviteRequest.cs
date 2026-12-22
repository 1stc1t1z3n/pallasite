using Pallasite.Networking;

namespace Pallasite.API.Packets.Party;

// Client sends VID of the target player to invite
[Packet(0x48, EDirection.INCOMING, Sequence = true)]
[PacketGenerator]
public partial class PartyInviteRequest
{
    [Field(0)] public uint Vid { get; set; }
}
