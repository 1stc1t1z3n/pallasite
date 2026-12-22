using Pallasite.Game.Packets.General;
using Pallasite.Networking;

namespace Pallasite.API.Packets.QuickBar;

[Packet(0x10, EDirection.INCOMING, Sequence = true)]
[PacketGenerator]
public partial class QuickBarAdd
{
    [Field(0)] public byte Position { get; set; }
    [Field(1)] public QuickSlot Slot { get; set; } = new QuickSlot();
}
