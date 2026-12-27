using Pallasite.API;

namespace Pallasite.Game;

public static partial class Texts
{
    /// <summary>Fights, duels and deaths</summary>
    public static class Combat
    {
        public static readonly Text RestartWait = new("combat.restart-wait",
            "Ainda não podes recomeçar: faltam {0} segundos.", "You cannot restart yet: {0} seconds left.");

        public static readonly Text RestartNotHere = new("combat.restart-not-here",
            "Aqui não podes recomeçar no mesmo sítio: recomeça na cidade.",
            "You cannot restart on the spot here: restart in town.");

        public static readonly Text SafeZone = new("combat.safe-zone",
            "Zona segura: aqui não podes atacar outros jogadores.",
            "Safe zone: you cannot attack other players here.");

        public static readonly Text DeathLost = new("combat.death-lost",
            "Perdeste {0} de experiência com a morte.", "You lost {0} experience in the death.");

        public static readonly Text DeathMayCost = new("combat.death-may-cost",
            "Se recomeçares aqui, podes perder experiência. Na cidade não perdes nada.",
            "If you restart here, you may lose experience. In town you lose nothing.");

        public static readonly Text DeathNothingLost = new("combat.death-nothing-lost",
            "A morte não te custou experiência.", "The death cost you no experience.");

        public static readonly Text DeathProtected = new("combat.death-protected",
            "O efeito que te protege da perda de experiência gastou-se e não perdeste nada.",
            "The effect that protects you from losing experience was used up and you lost nothing.");

        public static readonly Text RankSpared = new("combat.rank-spared",
            "Tiveste sorte: a tua graduação não desceu.",
            "Lucky you: your rank did not drop.");

        public static readonly Text RankNegative = new("combat.rank-negative",
            "A tua graduação é agora negativa: a partir do nível {0}, podes perder itens ao morrer.",
            "Your rank is now negative: from level {0} on, you may lose items when you die.");

        public static readonly Text DeathItemsLost = new("combat.death-items-lost",
            "Perdeste com a morte: {0}.", "You lost in the death: {0}.");
    }
}
