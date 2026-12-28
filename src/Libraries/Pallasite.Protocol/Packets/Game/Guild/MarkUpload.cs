using Pallasite.Networking;

namespace Pallasite.API.Packets.Guild;

/// <summary>A guild's new mark: 16x12 pixels, blue green red alpha, from the top left; all zero takes the mark down. Never answered</summary>
[Packet(0x66, EDirection.INCOMING)]
[PacketGenerator]
public partial class MarkUpload
{
    [Field(0)] public uint GuildId { get; set; }
    [Field(1, ArrayLength = 768)] public byte[] Picture { get; set; } = new byte[768];
}
