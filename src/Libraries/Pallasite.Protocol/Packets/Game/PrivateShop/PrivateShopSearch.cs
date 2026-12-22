using Pallasite.Networking;

namespace Pallasite.API.Packets.PrivateShop;

/// <summary>
/// Matches TPacketCGPrivateShopSearch (CG 216). 65 bytes with the sequence byte: job (1), mask type (1), mask sub (4),
/// refine min and max (4 each), level min and max, yang min and max, item name (25 bytes), cheque min and max (4 each).
/// </summary>
[Packet(0xD8, EDirection.INCOMING, Sequence = true)]
[PacketGenerator]
public partial class PrivateShopSearch
{
    [Field(0)] public byte Job { get; set; }
    [Field(1)] public byte MaskType { get; set; }
    [Field(2)] public int MaskSub { get; set; }
    [Field(3)] public int MinRefine { get; set; }
    [Field(4)] public int MaxRefine { get; set; }
    [Field(5)] public int MinLevel { get; set; }
    [Field(6)] public int MaxLevel { get; set; }
    [Field(7)] public int MinGold { get; set; }
    [Field(8)] public int MaxGold { get; set; }
    [Field(9, Length = 25)] public string ItemName { get; set; } = "";
    [Field(10)] public int MinCheque { get; set; }
    [Field(11)] public int MaxCheque { get; set; }
}
