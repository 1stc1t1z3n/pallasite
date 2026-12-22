using Pallasite.Networking;

namespace Pallasite.API.Packets;

// Client sends SYNC_POSITION (0x08) after it pushes its victims back (knockback).
// The size field = 3 + N*12 (includes the header byte per Metin2 convention).
// Followed by the sequence byte.
[Packet(0x08, EDirection.INCOMING, Sequence = true)]
[PacketGenerator]
public partial class SyncPosition
{
    // the size field in raw bytes = 3 + Data.Length; generator computes: __Size = size - 2 - 1 = Data.Length
    [Field(0)] public ushort Size => (ushort)(Data.Length + 3);
    public byte[] Data { get; set; } = [];
}
