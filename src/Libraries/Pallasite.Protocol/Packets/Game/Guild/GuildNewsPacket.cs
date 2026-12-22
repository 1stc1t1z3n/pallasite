using Pallasite.API.Game.Guild;
using Pallasite.Networking;

namespace Pallasite.API.Packets.Guild;

[Packet(0x4B, EDirection.OUTGOING)]
[SubPacket(0x09, 1)]
[PacketGenerator]
public partial class GuildNewsPacket
{
    /// <summary>TPacketGCGuild, sub header 9: the whole packet, header included, as the client splits its stream by it</summary>
    [Field(0)]
    public ushort Size => (ushort)(HeaderSize + GuildNews.WireSize * News.Length);

    // header (1), size (2), sub header (1), count (1)
    private const int HeaderSize = 5;

    [Field(1)] public byte Count => (byte)News.Length;
    [Field(2)] public GuildNews[] News { get; set; } = [];
}

public class GuildNews
{
    /// <summary>id (4), the name of the player with its terminator (25) and the text with its terminator (51)</summary>
    public const int WireSize = sizeof(uint) + PlayerConstants.PLAYER_NAME_MAX_LENGTH + GuildConstants.NEWS_MESSAGE_MAX_LENGTH + 1;

    [Field(0)] public uint NewsId { get; set; }

    [Field(1, Length = PlayerConstants.PLAYER_NAME_MAX_LENGTH)]
    public string PlayerName { get; set; } = "";

    [Field(2, Length = GuildConstants.NEWS_MESSAGE_MAX_LENGTH + 1)]
    public string Message { get; set; } = "";
}
