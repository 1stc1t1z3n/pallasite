using Pallasite.API;

namespace Pallasite.Game;

public static partial class Texts
{
    /// <summary>Fishing (docs/design/items/fishing.md)</summary>
    public static class Angling
    {
        public static readonly Text Disabled = new("fishing.disabled",
            "A pesca não está disponível.",
            "Fishing is not available.");

        public static readonly Text Level = new("fishing.level",
            "Podes pescar a partir do nível {0}.",
            "You can fish from level {0}.");

        public static readonly Text NoRod = new("fishing.no-rod",
            "Precisas de uma cana de pesca na mão.",
            "You need a fishing rod in your hand.");

        public static readonly Text NoBait = new("fishing.no-bait",
            "A cana não tem isco.",
            "The rod has no bait.");

        public static readonly Text NoWater = new("fishing.no-water",
            "Não há água à tua frente.",
            "There is no water in front of you.");

        public static readonly Text NoFish = new("fishing.no-fish",
            "Não há peixe aqui.",
            "There are no fish here.");

        public static readonly Text TooSoon = new("fishing.too-soon",
            "Acabaste de lançar. Espera um pouco.",
            "You have just cast. Wait a little.");

        public static readonly Text TooMany = new("fishing.too-many",
            "Lançaste muitas vezes. Descansa um pouco.",
            "You have cast many times. Rest a little.");

        public static readonly Text GotAway = new("fishing.got-away",
            "O peixe escapou-se.",
            "The fish got away.");

        public static readonly Text Caught = new("fishing.caught",
            "Apanhaste {0}!",
            "You caught {0}!");

        public static readonly Text NoRoom = new("fishing.no-room",
            "Não tens espaço na mochila para o peixe: perdeu-se.",
            "You have no room in your bag for the fish: it is lost.");

        public static readonly Text Trained = new("fishing.trained",
            "A cana treinou: {0}/{1} pontos.",
            "The rod trained: {0}/{1} points.");

        public static readonly Text TrainedFull = new("fishing.trained-full",
            "A cana está cheia de pontos: leva-a ao Pescador para a melhorar.",
            "The rod is full of points: take it to the Fisherman to upgrade it.");

        public static readonly Text BaitOn = new("fishing.bait-on",
            "Isco posto: a cana ganha {0} de força.",
            "Bait on the rod: it adds {0} strength.");

        public static readonly Text BaitWhileFishing = new("fishing.bait-while-fishing",
            "Não podes trocar o isco enquanto pescas.",
            "You cannot change the bait while you fish.");

        public static readonly Text BaitNeedsRod = new("fishing.bait-needs-rod",
            "O isco usa-se na cana que tens na mão.",
            "Bait is used on the rod you hold.");

        public static readonly Text UpgradeWorn = new("fishing.upgrade-worn",
            "Tira a cana da mão primeiro.",
            "Take the rod off first.");

        public static readonly Text UpgradeNotFull = new("fishing.upgrade-not-full",
            "A cana ainda não está cheia: {0}/{1} pontos.",
            "The rod is not full yet: {0}/{1} points.");

        public static readonly Text UpgradeLast = new("fishing.upgrade-last",
            "Esta cana já não melhora mais.",
            "This rod cannot be upgraded further.");

        public static readonly Text UpgradeOk = new("fishing.upgrade-ok",
            "A cana passou a +{0}.",
            "The rod is now +{0}.");

        public static readonly Text UpgradeFailed = new("fishing.upgrade-failed",
            "A melhoria falhou: a cana ficou +{0}.",
            "The upgrade failed: the rod is now +{0}.");

        public static readonly Text MarbleOn = new("fishing.marble-on",
            "A Conta de Pesca mostra-te o peixe durante {0} minutos.",
            "The Fishing Marble shows you the fish for {0} minutes.");

        public static readonly Text NoCampfire = new("fishing.no-campfire",
            "Não podes acender uma fogueira aqui.",
            "You cannot light a campfire here.");

        public static readonly Text CampfireBurning = new("fishing.campfire-burning",
            "Já tens uma fogueira acesa.",
            "You already have a campfire burning.");

        public static readonly Text CampfireNoPlace = new("fishing.campfire-no-place",
            "Não há chão firme à tua frente para a fogueira.",
            "There is no firm ground in front of you for the campfire.");

        public static readonly Text CampfireLit = new("fishing.campfire-lit",
            "A fogueira arde durante {0} segundos.",
            "The campfire burns for {0} seconds.");

        public static readonly Text CampfireTooFar = new("fishing.campfire-too-far",
            "Estás longe demais da fogueira.",
            "You are too far from the campfire.");

        public static readonly Text CampfireNotFish = new("fishing.campfire-not-fish",
            "Isto não se grelha.",
            "This cannot be grilled.");

        public static readonly Text Grilled = new("fishing.grilled",
            "Grelhaste: {0}.",
            "Grilled: {0}.");

        public static readonly Text MarbleBusy = new("fishing.marble-busy",
            "Não podes usar a Conta de Pesca agora.",
            "You cannot use the Fishing Marble now.");

        public static readonly Text CampfireBusy = new("fishing.campfire-busy",
            "Não podes acender a fogueira agora.",
            "You cannot light the campfire now.");

        public static readonly Text GrillBusy = new("fishing.grill-busy",
            "Não podes grelhar isto agora.",
            "You cannot grill this now.");

        public static readonly Text UpgradeBusy = new("fishing.upgrade-busy",
            "Não podes melhorar a cana agora.",
            "You cannot upgrade the rod now.");
    }
}
