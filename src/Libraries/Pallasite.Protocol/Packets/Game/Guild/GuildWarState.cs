using Pallasite.Networking;

namespace Pallasite.API.Packets.Guild;

/// <summary>What a guild war is for the guild of the player it goes to, in the order of the client's own list</summary>
public enum GuildWarPhase : byte
{
    None = 0,
    SendDeclare = 1,
    Refuse = 2,
    ReceiveDeclare = 3,
    WaitStart = 4,
    Cancel = 5,
    OnWar = 6,
    End = 7
}

/// <summary>
/// Matches TPacketGCGuildWar (GC 75, sub header 15). 14 bytes: size (2), sub header, own guild (4), enemy guild (4),
/// war type (1), state (1). The names of the guilds come before it in <see cref="GuildName"/>.
/// </summary>
[Packet(0x4B, EDirection.OUTGOING)]
[SubPacket(0x0F, 1)]
[PacketGenerator]
public partial class GuildWarState
{
    [Field(0)] public ushort Size => (ushort)GetSize();
    [Field(1)] public uint Guild { get; set; }
    [Field(2)] public uint Enemy { get; set; }
    [Field(3)] public byte Type { get; set; }
    [Field(4)] public GuildWarPhase Phase { get; set; }
}
