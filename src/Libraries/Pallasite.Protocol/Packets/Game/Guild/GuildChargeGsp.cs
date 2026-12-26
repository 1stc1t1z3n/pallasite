using Pallasite.Networking;

namespace Pallasite.API.Packets.Guild;

/// <summary>
/// Matches TPacketCGGuild (CG 80), sub header 12. 7 bytes with the sequence byte: points of spirit asked (4).
/// </summary>
[Packet(0x50, EDirection.INCOMING, Sequence = true)]
[SubPacket(0x0C, 0)]
[PacketGenerator]
public partial class GuildChargeGsp
{
    [Field(0)] public uint Points { get; set; }
}
