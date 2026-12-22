using Pallasite.API;

namespace Pallasite.Game;

public static partial class Texts
{
    /// <summary>The session of the account: a login from another place closes the one in the game</summary>
    public static class Session
    {
        public static readonly Text EnteredElsewhere = new("session.entered-elsewhere",
            "Entraram na tua conta a partir de outro sítio. Esta sessão vai fechar.",
            "Your account was logged in from another place. This session is closing.");

        public static readonly Text PreviousClosed = new("session.previous-closed",
            "A tua sessão anterior foi fechada para poderes entrar.",
            "Your previous session was closed so that you could log in.");
    }
}
