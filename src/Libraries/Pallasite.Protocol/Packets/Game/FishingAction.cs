using Pallasite.Networking;

namespace Pallasite.API.Packets;

/// <summary>
/// CG 82, no named struct. 3 bytes with the sequence byte: the rotation of the cast, in steps of 5 degrees.
/// </summary>
[Packet(0x52, EDirection.INCOMING, Sequence = true)]
[PacketGenerator]
public partial class FishingAction
{
    [Field(0)] public byte Rotation { get; set; }
}
