using Pallasite.Networking;

namespace Pallasite.Game.Packets.General;

public class ItemBonus
{
    [Field(0)] public byte BonusId { get; set; }
    [Field(1)] public short Value { get; set; }
}
