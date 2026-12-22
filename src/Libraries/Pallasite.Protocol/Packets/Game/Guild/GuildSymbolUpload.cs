using Pallasite.Networking;

namespace Pallasite.API.Packets.Guild;

/// <summary>
/// Matches TPacketCGSymbolUpload (CG 112). Header (1), size (2, the whole packet: 7 + the image), guild id (4), then the symbol
/// image. Sent WITHOUT the sequence byte. The image is limited by the packet buffer (<see cref="NetworkingConstants.BufferSize"/>).
/// </summary>
[Packet(0x70, EDirection.INCOMING)]
[PacketGenerator]
public partial class GuildSymbolUpload
{
    [Field(0)] public ushort Size => (ushort)(Data.Length + 7);
    [Field(1)] public uint Handle { get; set; }
    public byte[] Data { get; set; } = [];
}
