using Pallasite.API.Game.Types.Players;
using Pallasite.Networking;

namespace Pallasite.API.Packets;

/// <summary>Matches TPacketGCChangeName (GC 107): character id (4), name (25 bytes, zero padded)</summary>
[Packet(0x6B, EDirection.OUTGOING)]
[PacketGenerator]
public partial class ChangeNameSuccess
{
    [Field(0)] public uint Id { get; set; }
    [Field(1, Length = PlayerConstants.PLAYER_NAME_MAX_LENGTH)] public string Name { get; set; } = "";
}
