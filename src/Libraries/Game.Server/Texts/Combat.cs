using Pallasite.API;

namespace Pallasite.Game;

public static partial class Texts
{
    /// <summary>Fights, duels and deaths</summary>
    public static class Combat
    {
        public static readonly Text SafeZone = new("combat.safe-zone",
            "Zona segura: aqui não podes atacar outros jogadores.",
            "Safe zone: you cannot attack other players here.");

        public static readonly Text RankSpared = new("combat.rank-spared",
            "Tiveste sorte: a tua graduação não desceu.",
            "Lucky you: your rank did not drop.");

        /// <summary>{0}: the other player</summary>
        public static readonly Text DuelStarted = new("combat.duel-started",
            "O duelo com {0} começou!",
            "The duel with {0} has started!");

        /// <summary>{0}: who challenges</summary>
        public static readonly Text DuelChallenged = new("combat.duel-challenged",
            "{0} desafiou-te para um duelo. Usa /pvp {0} para aceitar.",
            "{0} challenged you to a duel. Type /pvp {0} to accept.");

        /// <summary>{0}: who was challenged</summary>
        public static readonly Text DuelChallenge = new("combat.duel-challenge",
            "Desafiaste {0} para um duelo.",
            "You challenged {0} to a duel.");
    }
}
