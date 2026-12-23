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

        public static readonly Text UseArena = new("match.use-arena",
            "Estás num combate de arena: usa /arena leave para desistir.", "You are in an arena match: use /arena leave to give up.");

        public static readonly Text RoundWon = new("match.round-won", "Ronda {0} para {1} ({2})", "Round {0} to {1} ({2})");

        public static readonly Text RoundDrawn = new("match.round-drawn", "Ronda {0} empatada ({1})", "Round {0} drawn ({1})");

        public static readonly Text MatchWon = new("match.won", "Combate para {0} ({1})", "Match won by {0} ({1})");

        public static readonly Text MatchDrawn = new("match.drawn", "Combate empatado ({0})", "Match drawn ({0})");

        public static readonly Text NoTransfer = new("match.no-transfer",
            "Não podes largar nem apanhar itens ou yang durante um combate de arena.", "You cannot drop or pick up items or yang during an arena match.");
    }
}
