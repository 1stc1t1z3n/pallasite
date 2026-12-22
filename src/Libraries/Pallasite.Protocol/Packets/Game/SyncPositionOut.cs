using Pallasite.Networking;

namespace Pallasite.API.Packets;

/// <summary>
/// TPacketGCSyncPosition (GC 0x05, S2-08): the positions a client synced (knockback), sent on to the players around
/// it. Same layout as <see cref="SyncPosition"/>: header, size (2), then N x {VID 4, x 4, y 4}.
/// </summary>
[Packet(0x05, EDirection.OUTGOING)]
[PacketGenerator]
public partial class SyncPositionOut
{
    [Field(0)] public ushort Size => (ushort)(Data.Length + 3);
    public byte[] Data { get; set; } = [];
}
