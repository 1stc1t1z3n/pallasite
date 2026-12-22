using Pallasite.API.Game.Types.Items;
using Pallasite.Networking;

namespace Pallasite.API.Packets;

/// <summary>
/// Matches TPacketCGItemDrop (CG 12). 13 bytes with the sequence byte: window, cell, yang (4), cheque (4).
/// Sent when the player drops yang and cheque on the ground; <see cref="ItemDrop"/> (CG 20) drops an item.
/// </summary>
[Packet(0x0C, EDirection.INCOMING, Sequence = true)]
[PacketGenerator]
public partial class ItemDropMoney
{
    [Field(0)] public WindowType Window { get; set; }
    [Field(1)] public ushort Position { get; set; }
    [Field(2)] public uint Gold { get; set; }
    [Field(3)] public uint Cheque { get; set; }
}
