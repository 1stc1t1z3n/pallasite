using Pallasite.Networking;

namespace Pallasite.API.Packets;

/// <summary>
/// The answer of the game server when it does not let a login in (TPacketGCLoginFailure, header 7): the header and a status of 9 bytes. The client
/// knows "FULL" (a server that is full) and says so at the login window. It is the same packet the auth server sends, in the game server's own set.
/// </summary>
[Packet(0x07, EDirection.OUTGOING)]
[PacketGenerator]
public partial class GameLoginFailed
{
    [Field(0, Length = 9)] public string Status { get; set; } = "";
}
