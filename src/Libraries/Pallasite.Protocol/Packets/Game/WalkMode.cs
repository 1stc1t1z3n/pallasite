using Pallasite.Networking;

namespace Pallasite.API.Packets;

/// <summary>
/// Whether a character walks or runs, told to the player and to those around him (docs/design/characters/running-stamina.md).
/// The original's <c>TPacketGCWalkMode</c> (header 111 = 0x6F, 6 bytes: byte header, uint32 vid, byte mode; no padding)
/// </summary>
[Packet(0x6F, EDirection.OUTGOING)]
[PacketGenerator]
public partial class WalkMode
{
    public const byte Run = 0;
    public const byte Walk = 1;

    [Field(0)] public uint Vid { get; set; }
    [Field(1)] public byte Mode { get; set; }
}
