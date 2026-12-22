using Pallasite.Networking;

namespace Pallasite.API.Packets;

/// <summary>
/// One point of the player changed (TPacketGCPointChange, 17 bytes): the client takes the new value, as the
/// whole <see cref="CharacterPoints"/> gives it, for the player whose VID is its own. The client reads the header as
/// four bytes: the three after it are zero.
/// </summary>
[Packet(0x11, EDirection.OUTGOING)]
[PacketGenerator]
public partial class CharacterPointChange
{
    [Field(0)] public ushort HeaderRest { get; set; }
    [Field(1)] public byte HeaderLast { get; set; }
    [Field(2)] public uint Vid { get; set; }
    [Field(3)] public byte Type { get; set; }

    /// <summary>How much it changed</summary>
    [Field(4)] public int Amount { get; set; }

    /// <summary>Its new value, the bytes <see cref="CharacterPoints"/> would carry</summary>
    [Field(5)] public int Value { get; set; }
}
