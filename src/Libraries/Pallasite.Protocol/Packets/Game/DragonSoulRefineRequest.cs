using Pallasite.Networking;

namespace Pallasite.API.Packets;

/// <summary>
/// Matches TPacketCGDragonSoulRefine (CG 205). 47 bytes, WITHOUT the sequence byte: sub type (1), then 15 item
/// positions (window, cell: 3 bytes each). See docs/design/client/client-packets.md.
/// </summary>
[Packet(0xCD, EDirection.INCOMING)]
[PacketGenerator]
public partial class DragonSoulRefineRequest
{
    [Field(0)] public byte SubType { get; set; }
    [Field(1, ArrayLength = 15)] public DragonSoulSlot[] Slots { get; set; } = new DragonSoulSlot[15];
}
