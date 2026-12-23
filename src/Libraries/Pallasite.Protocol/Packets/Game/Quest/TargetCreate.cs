using Pallasite.Networking;

namespace Pallasite.API.Packets.Quest;

/// <summary>
/// Matches TPacketGCTargetCreateNew (GC 125, packed to 1): puts a target in the client's minimap and, for a character, an arrow on it.
/// A place (type 1) has no position yet: <see cref="TargetUpdate"/> gives it. A character (type 2) is followed by its VID.
/// The name is zero filled (33 bytes) in the client's code page.
/// </summary>
[Packet(0x7D, EDirection.OUTGOING)]
[PacketGenerator]
public partial class TargetCreate
{
    public const byte Place = 1, Character = 2;

    /// <summary>The target's number: the same one names it in <see cref="TargetUpdate"/> and <see cref="TargetDelete"/></summary>
    [Field(0)] public int Id { get; set; }

    [Field(1, Length = 33)] public string Name { get; set; } = "";

    /// <summary>The character the arrow follows (type 2); 0 for a place</summary>
    [Field(2)] public uint Vid { get; set; }

    [Field(3)] public byte Type { get; set; } = Place;
}
