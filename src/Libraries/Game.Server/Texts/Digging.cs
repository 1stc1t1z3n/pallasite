using Pallasite.API;

namespace Pallasite.Game;

public static partial class Texts
{
    /// <summary>Mining (docs/design/mining.md)</summary>
    public static class Digging
    {
        public static readonly Text Disabled = new("mining.disabled",
            "A mineração não está disponível.",
            "Mining is not available.");

        public static readonly Text Level = new("mining.level",
            "Podes minerar a partir do nível {0}.",
            "You can mine from level {0}.");

        public static readonly Text NoPickaxe = new("mining.no-pickaxe",
            "Precisas de uma picareta na mão.",
            "You need a pickaxe in your hand.");

        public static readonly Text TooFar = new("mining.too-far",
            "Estás demasiado longe do filão.",
            "You are too far from the vein.");

        public static readonly Text TooSoon = new("mining.too-soon",
            "Espera um pouco antes de voltares a escavar.",
            "Wait a little before you dig again.");

        public static readonly Text Started = new("mining.started",
            "Começas a escavar.",
            "You start digging.");

        public static readonly Text Stopped = new("mining.stopped",
            "Deixaste de escavar.",
            "You stop digging.");

        public static readonly Text Found = new("mining.found",
            "Encontraste {0} de minério.",
            "You found {0} ore.");

        public static readonly Text Nothing = new("mining.nothing",
            "Não encontraste nada.",
            "You found nothing.");

        public static readonly Text Trained = new("mining.trained",
            "A picareta ganhou experiência: {0}/{1}.",
            "The pickaxe gained experience: {0}/{1}.");

        public static readonly Text TrainedFull = new("mining.trained-full",
            "A picareta está cheia ({0}/{1}). Leva-a ao ferreiro para a melhorar.",
            "The pickaxe is full ({0}/{1}). Take it to the smith to upgrade it.");

        public static readonly Text NotSaved = new("mining.not-saved",
            "Não foi possível guardar. Tenta outra vez.",
            "It could not be saved. Try again.");

        public static readonly Text UpgradeWorn = new("mining.upgrade-worn",
            "Tira a picareta antes de a entregares.",
            "Take the pickaxe off before you give it.");

        public static readonly Text UpgradeLast = new("mining.upgrade-last",
            "Esta picareta já é a melhor.",
            "This is the best pickaxe.");

        public static readonly Text UpgradeNotFull = new("mining.upgrade-not-full",
            "A picareta ainda não está cheia ({0}/{1}).",
            "The pickaxe is not full yet ({0}/{1}).");

        public static readonly Text UpgradeOk = new("mining.upgrade-ok",
            "A picareta foi melhorada para +{0}.",
            "The pickaxe was upgraded to +{0}.");

        public static readonly Text UpgradeFailed = new("mining.upgrade-failed",
            "A melhoria falhou. A picareta continua a ser +{0} e perdeu {1} pontos.",
            "The upgrade failed. The pickaxe stays +{0} and lost {1} points.");

        public static readonly Text UpgradeFailedDown = new("mining.upgrade-failed-down",
            "A melhoria falhou. A picareta desceu para +{0}.",
            "The upgrade failed. The pickaxe went down to +{0}.");

        public static readonly Text Busy = new("mining.busy",
            "Não é possível agora.",
            "That is not possible now.");

        public static readonly Text NoRoom = new("mining.no-room",
            "Não tens espaço na mochila.",
            "You have no room in your bag.");

        public static readonly Text SmeltFew = new("mining.smelt-few",
            "Precisas de pelo menos {0} de minério.",
            "You need at least {0} ore.");

        public static readonly Text SmeltNoStone = new("mining.smelt-no-stone",
            "Falta uma pedra espiritual.",
            "You need a spirit stone.");

        public static readonly Text SmeltNoYang = new("mining.smelt-no-yang",
            "Precisas de {0} yang.",
            "You need {0} yang.");

        public static readonly Text SmeltOk = new("mining.smelt-ok",
            "Fundiste o minério.",
            "The ore was smelted.");

        public static readonly Text SmeltFailed = new("mining.smelt-failed",
            "A fundição falhou. Perdeste o minério, a pedra e o yang.",
            "The smelting failed. The ore, the stone and the yang are lost.");
    }
}
