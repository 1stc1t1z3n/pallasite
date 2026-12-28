using Pallasite.Networking;

namespace Pallasite.API.Packets.Guild;

/// <summary>A sheet of marks as the client has it: the CRC-32 of each of its 80 blocks, unpacked. Always answered with <see cref="MarkSheet"/></summary>
[Packet(0x65, EDirection.INCOMING)]
[PacketGenerator]
public partial class MarkSheetRequest
{
    [Field(0)] public byte Sheet { get; set; }
    [Field(1, ArrayLength = 80)] public uint[] BlockCrcs { get; set; } = new uint[80];
}
