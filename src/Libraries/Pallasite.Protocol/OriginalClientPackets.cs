using System.Collections.Frozen;

namespace Pallasite.Networking;

/// <summary>
/// SEC-04: client packets of the original protocol that we do not define, with their fixed size in bytes
/// (header and trailing sequence byte included). The server skips them, so a client sending one stays connected.
/// What is left here is not for the game server: the login of the auth server, the guild mark connection, the
/// handshake of the original protocol, the foreign logins and the answers of the client's anti-cheat (S2-21: read,
/// counted and dropped, never a proof of anything). Every game packet of the client is defined (S2-18,
/// docs/design/client/client-packets.md); a header that is in neither place closes the connection, as does an unknown
/// sub header of a defined header.
/// </summary>
public static class OriginalClientPackets
{
    public static readonly FrozenDictionary<byte, int> Sizes = new Dictionary<byte, int>
    {
        [0x01] = 50, // login
        [0x6F] = 66, // login3 (defined on the auth server only)
        [0x74] = 51, // login5 openid
        [0xC9] = 7, // runup matrix answer (S2-21)
        [0xCA] = 11, // passpod answer
        [0xCB] = 403, // HackShield answer, no sequence byte (S2-21)
        [0xCC] = 129, // XTrap answer, no sequence byte (S2-21)
        [0xFB] = 261, // key agreement (no sequence)
        [0xFC] = 14, // time sync
        [0xFD] = 68, // client version
    }.ToFrozenDictionary();
}
