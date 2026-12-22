using Pallasite.Networking;

namespace Pallasite.API.Packets.Refine;

/// <summary>
/// What the client answers to the refine window (CG 96, TPacketCGRefine): header, position (1) and
/// type (1); 3 bytes, packed, and the sequence byte. <c>pos</c> is the inventory cell of the item and <c>type</c>
/// the kind the server announced (<see cref="RefineInformation.Type"/>); 255 and 255 is "cancel".
/// </summary>
[Packet(0x60, EDirection.INCOMING, Sequence = true)]
[PacketGenerator]
public partial class RefineRequest
{
    public const byte CANCEL = 255;

    [Field(0)] public byte Position { get; set; }
    [Field(1)] public byte Type { get; set; }
}
