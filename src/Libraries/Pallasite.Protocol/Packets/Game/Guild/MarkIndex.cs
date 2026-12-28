using Pallasite.Networking;

namespace Pallasite.API.Packets.Guild;

/// <summary>Per guild with a mark: its number (2) and its mark's number (2)</summary>
[Packet(0x66, EDirection.OUTGOING)]
[PacketGenerator]
public partial class MarkIndex
{
    [Field(0)] public uint Size => (uint)(Data.Length + 7);
    [Field(1)] public ushort Count { get; set; }
    public byte[] Data { get; set; } = [];
}
