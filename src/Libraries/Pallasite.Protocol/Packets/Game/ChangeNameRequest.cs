using Pallasite.Networking;

namespace Pallasite.API.Packets;

/// <summary>
/// Matches TPacketCGChangeName (CG 106). 28 bytes with the sequence byte: character slot of the select screen (1),
/// name (25 bytes, zero padded).
/// </summary>
[Packet(0x6A, EDirection.INCOMING, Sequence = true)]
[PacketGenerator]
public partial class ChangeNameRequest
{
    [Field(0)] public byte Index { get; set; }
    [Field(1, Length = PlayerConstants.PLAYER_NAME_MAX_LENGTH)] public string Name { get; set; } = "";
}
