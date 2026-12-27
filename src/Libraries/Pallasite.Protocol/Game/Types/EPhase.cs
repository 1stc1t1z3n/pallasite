namespace Pallasite.API.Game.Types;

public enum EPhase : byte
{
    /// <summary>
    /// No phase. Sent as the last packet of a finished log out: "close", and the client goes back to the login
    /// </summary>
    UNKNOWN = 0,
    HANDSHAKE = 1,
    LOGIN = 2,
    SELECT = 3,
    LOADING = 4,
    GAME = 5,
    AUTH = 10
}