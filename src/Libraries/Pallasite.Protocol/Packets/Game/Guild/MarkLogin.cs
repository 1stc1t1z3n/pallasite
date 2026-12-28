using Pallasite.Networking;

namespace Pallasite.API.Packets.Guild;

/// <summary>Turns a new connection into the guild mark connection, in place of the handshake reply: the pair the character list gave. No
/// sequence byte, as all the mark packets</summary>
[Packet(0x64, EDirection.INCOMING)]
[PacketGenerator]
public partial class MarkLogin : ISensitivePacket
{
    [Field(0)] public uint Handle { get; set; }
    [Field(1)] public uint Key { get; set; }
}
