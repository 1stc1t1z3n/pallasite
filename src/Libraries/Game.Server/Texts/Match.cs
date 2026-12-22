using Pallasite.API;

namespace Pallasite.Game;

public static partial class Texts
{
    /// <summary>What a match refuses (docs/design/arenas.md, section 3)</summary>
    public static class Match
    {
        public static readonly Text NoRestart = new("match.no-restart",
            "Não podes renascer durante um combate de arena.", "You cannot restart during an arena match.");

        public static readonly Text NoPotion = new("match.no-potion",
            "Não podes usar poções durante um combate de arena.", "You cannot use potions during an arena match.");
    }
}
