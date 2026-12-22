using Pallasite.Game.Packets.General;
using Pallasite.Networking;

namespace Pallasite.API.Packets.Storage;

/// <summary>
/// Matches TPacketGCItemSet2 as sent for the item shop storage (GC 128): the layout of <see cref="SafeboxSetItem"/>.
/// </summary>
[Packet(0x80, EDirection.OUTGOING)]
[PacketGenerator]
public partial class MallSetItem
{
    [Field(0)] public byte Window { get; set; }
    [Field(1)] public ushort Position { get; set; }
    [Field(2)] public uint ItemId { get; set; }
    [Field(3)] public byte Count { get; set; }
    [Field(4)] public uint Flags { get; set; }
    [Field(5)] public uint AntiFlags { get; set; }
    [Field(6)] public byte Highlight { get; set; }
    [Field(7, ArrayLength = 3)] public int[] Sockets { get; set; } = new int[3];
    [Field(8, ArrayLength = 7)] public ItemBonus[] Bonuses { get; set; } = new ItemBonus[7] { new(), new(), new(), new(), new(), new(), new() };
}
