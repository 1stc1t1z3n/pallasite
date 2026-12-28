using Pallasite.Game.Packets.General;
using Pallasite.Networking;

namespace Pallasite.API.Packets;

/// <summary>One worn place of <see cref="ViewEquip"/>, 38 bytes; every byte of an empty one is zero</summary>
public class ViewEquipItem
{
    [Field(0)] public uint ItemId { get; set; }
    [Field(1)] public byte Count { get; set; }
    [Field(2, ArrayLength = 3)] public int[] Sockets { get; set; } = new int[3];

    [Field(3, ArrayLength = 7)]
    public ItemBonus[] Bonuses { get; set; } = new ItemBonus[7] { new(), new(), new(), new(), new(), new(), new() };
}

/// <summary>
/// What another character wears (TPacketGCViewEquip, GC 99), 1221 bytes: header, vid, then 32 worn places in the order of
/// <see cref="Pallasite.API.Game.Types.Items.EquipmentSlot"/>
/// </summary>
[Packet(0x63, EDirection.OUTGOING)]
[PacketGenerator]
public partial class ViewEquip
{
    public const int Places = 32;

    [Field(0)] public uint Vid { get; set; }
    [Field(1, ArrayLength = 32)] public ViewEquipItem[] Items { get; set; } = new ViewEquipItem[32];

    public ViewEquip()
    {
        for (var i = 0; i < Items.Length; i++) Items[i] = new ViewEquipItem();
    }
}
