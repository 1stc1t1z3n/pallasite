using Pallasite.API.Game.Types.Items;
using Pallasite.Networking;

namespace Pallasite.API.Packets;

/// <summary>
/// HEADER_CG_ITEM_DROP2 (20). The original client is built with the cheque option, so the packet carries the won
/// (cheque) between gold and count: header, item position
/// (window 1 + cell 2), gold (4), cheque (4), count (1); 13 bytes plus the sequence byte, packed.
/// </summary>
[Packet(0x14, EDirection.INCOMING, Sequence = true)]
[PacketGenerator]
public partial class ItemDrop
{
    [Field(0)] public WindowType Window { get; set; }

    [Field(1)] public ushort Position { get; set; }

    [Field(2)] public uint Gold { get; set; }

    [Field(3)] public uint Won { get; set; }

    [Field(4)] public byte Count { get; set; }
}
