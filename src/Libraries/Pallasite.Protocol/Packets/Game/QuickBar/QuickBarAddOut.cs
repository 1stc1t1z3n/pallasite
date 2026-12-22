using Pallasite.Game.Packets.General;
using Pallasite.Networking;

namespace Pallasite.API.Packets.QuickBar;

[Packet(0x1C, EDirection.OUTGOING)]
[PacketGenerator]
public partial class QuickBarAddOut
{
    [Field(0)] public byte Position { get; set; }
    [Field(1)] public QuickSlot Slot { get; set; } = new QuickSlot();
}
