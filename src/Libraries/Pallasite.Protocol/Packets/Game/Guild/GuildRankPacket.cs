using Pallasite.API.Game.Guild;
using Pallasite.API.Game.Types.Guild;
using Pallasite.Networking;

namespace Pallasite.API.Packets.Guild;

[Packet(0x4B, EDirection.OUTGOING)]
[SubPacket(0x03, 1)]
[PacketGenerator]
public partial class GuildRankPacket
{
    // the whole packet, as the client splits the stream by it: header (1), size (2), sub header (1), count (1), 11 bytes a rank
    [Field(0)] public ushort Size => (ushort)(5 + 11 * Ranks.Length);
    [Field(1)] public byte Length { get; set; } = GuildConstants.RANKS_LENGTH;

    [Field(2, ArrayLength = GuildConstants.RANKS_LENGTH)]
    public GuildRankDataPacket[] Ranks { get; set; } = [];
}

public class GuildRankDataPacket
{
    [Field(0)] public byte Rank { get; set; }
    [Field(1, Length = 9)] public string Name { get; set; } = "";
    [Field(2)] public GuildRankPermissions Permissions { get; set; }
}
