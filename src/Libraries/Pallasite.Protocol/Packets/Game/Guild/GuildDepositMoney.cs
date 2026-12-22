using Pallasite.Networking;

namespace Pallasite.API.Packets.Guild;

/// <summary>
/// Matches TPacketCGGuild (CG 80), sub header 13. 7 bytes with the sequence byte: yang (4).
/// </summary>
[Packet(0x50, EDirection.INCOMING, Sequence = true)]
[SubPacket(0x0D, 0)]
[PacketGenerator]
public partial class GuildDepositMoney
{
    [Field(0)] public uint Money { get; set; }
}
