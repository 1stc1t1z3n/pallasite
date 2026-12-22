using Pallasite.Networking;

namespace Pallasite.API.Packets.Guild;

/// <summary>
/// Matches TPacketCGGuild (CG 80), sub header 1. 7 bytes with the sequence byte: player id (4).
/// </summary>
[Packet(0x50, EDirection.INCOMING, Sequence = true)]
[SubPacket(0x01, 0)]
[PacketGenerator]
public partial class GuildRemoveMemberRequest
{
    [Field(0)] public uint PlayerId { get; set; }
}
