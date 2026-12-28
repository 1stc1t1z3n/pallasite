using Pallasite.Networking;

namespace Pallasite.API.Packets.Guild;

/// <summary>The blocks of a sheet that differ from the client's: per block its number (1), the length of what follows (4) and the block packed
/// with LZO1X</summary>
[Packet(0x64, EDirection.OUTGOING)]
[PacketGenerator]
public partial class MarkSheet
{
    [Field(0)] public uint Size => (uint)(Data.Length + 10);
    [Field(1)] public byte Sheet { get; set; }
    [Field(2)] public uint Count { get; set; }
    public byte[] Data { get; set; } = [];
}
