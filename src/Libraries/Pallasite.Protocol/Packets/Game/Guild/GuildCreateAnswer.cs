using Pallasite.API.Game.Guild;
using Pallasite.Networking;

namespace Pallasite.API.Packets.Guild;

/// <summary>
/// Matches TPacketCGAnswerMakeGuild (CG 81). 15 bytes with the sequence byte: the guild name (13 bytes, zero padded).
/// </summary>
[Packet(0x51, EDirection.INCOMING, Sequence = true)]
[PacketGenerator]
public partial class GuildCreateAnswer
{
    [Field(0, Length = GuildConstants.NAME_MAX_LENGTH + 1)] public string Name { get; set; } = "";
}
