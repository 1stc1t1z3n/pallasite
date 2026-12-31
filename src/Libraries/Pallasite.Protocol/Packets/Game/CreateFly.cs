using Pallasite.Networking;

namespace Pallasite.API.Packets;

/// <summary>
/// TPacketGCCreateFly (GC 70), 10 bytes, packed: header, the kind of the thing that flies (1), the vid it starts from (4),
/// the vid it goes to (4). A firework (docs/design/items/fireworks.md) goes from its user to its user; the client picks where
/// it bursts. The same header from the client is another packet (<see cref="Pallasite.API.Packets.Storage.SafeboxCheckin"/>)
/// </summary>
[Packet(0x46, EDirection.OUTGOING)]
[PacketGenerator]
public partial class CreateFly
{
    public byte Kind { get; set; }
    public uint StartVid { get; set; }
    public uint EndVid { get; set; }
}
