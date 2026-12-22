using Pallasite.API;

namespace Pallasite.Game;

public static partial class Texts
{
    /// <summary>Logging in and travelling between maps (the login itself answers with the client's status codes)</summary>
    public static class Travel
    {
        public static readonly Text CannotTravel = new("travel.cannot-travel",
            "Não é possível viajar para esse local neste momento.",
            "You cannot travel there right now.");
    }
}
