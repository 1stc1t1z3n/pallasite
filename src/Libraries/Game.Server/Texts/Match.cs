using Pallasite.API;

namespace Pallasite.Game;

public static partial class Texts
{
    /// <summary>What a match refuses (docs/design/arenas.md, section 3)</summary>
    public static class Match
    {
        public static readonly Text NoRestart = new("match.no-restart",
            "Não podes renascer durante um combate de arena.", "You cannot restart during an arena match.");

        public static readonly Text NoCopy = new("match.no-copy",
            "A arena não está disponível neste momento.", "The arena is not available right now.");

        public static readonly Text Countdown = new("match.countdown", "O combate começa em {0}...", "The round begins in {0}...");

        public static readonly Text NoUse = new("match.no-use",
            "Não podes usar itens durante um combate de arena.", "You cannot use items during an arena match.");
    }
}
