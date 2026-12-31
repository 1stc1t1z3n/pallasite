using Pallasite.API;

namespace Pallasite.Game;

public static partial class Texts
{
    /// <summary>Guild land (docs/design/guilds/guild-land.md)</summary>
    public static class Lands
    {
        public static readonly Text AgentButton = new("lands.agent-button", "Terreno", "Land");
        public static readonly Text Offer = new("lands.offer",
            "Este terreno custa {0} yang.\nSó o dono de uma Guild de nível {1} ou mais o pode comprar.",
            "This plot costs {0} yang.\nOnly the owner of a Guild of level {1} or higher can buy it.");
        public static readonly Text Buy = new("lands.buy", "Comprar", "Buy");
        public static readonly Text Cancel = new("lands.cancel", "Cancelar", "Cancel");
        public static readonly Text Bought = new("lands.bought", "[Guild] O terreno é da tua Guild.", "[Guild] The plot is your Guild's.");
        public static readonly Text Sold = new("lands.sold", "A Guild {0} comprou um terreno.", "The Guild {0} has bought a plot.");
        public static readonly Text NotLeader = new("lands.not-leader",
            "[Guild] Só o dono de uma Guild pode comprar um terreno.", "[Guild] Only the owner of a Guild can buy a plot.");
        public static readonly Text Level = new("lands.level",
            "[Guild] O nível da tua Guild não chega para este terreno.", "[Guild] Your Guild's level is too low for this plot.");
        public static readonly Text OnePlot = new("lands.one-plot", "[Guild] A tua Guild já tem um terreno.", "[Guild] Your Guild already has a plot.");
        public static readonly Text Taken = new("lands.taken", "[Guild] Este terreno já foi vendido.", "[Guild] This plot has been sold.");
        public static readonly Text NotEnoughYang = new("lands.not-enough-yang", "[Guild] Não tens yang suficiente.", "[Guild] You do not have enough yang.");
        public static readonly Text TooFar = new("lands.too-far", "[Guild] Estás demasiado longe.", "[Guild] You are too far away.");
        public static readonly Text TryAgain = new("lands.try-again", "[Guild] A compra não foi feita. Tenta outra vez.", "[Guild] The plot was not bought. Try again.");
        public static readonly Text Built = new("lands.built", "[Guild] O edifício está construído.", "[Guild] The building is built.");
        public static readonly Text BuildNotLeader = new("lands.build-not-leader", "[Guild] Só o dono da Guild pode construir.", "[Guild] Only the Guild's owner can build.");
        public static readonly Text PullDownNotLeader = new("lands.pull-down-not-leader", "[Guild] Só o dono da Guild pode demolir.", "[Guild] Only the owner of the Guild can pull down.");
        public static readonly Text CannotBuild = new("lands.cannot-build", "[Guild] Isso não pode ser construído.", "[Guild] That cannot be built.");
        public static readonly Text PulledDown = new("lands.pulled-down", "[Guild] O edifício foi demolido.", "[Guild] The building was pulled down.");
        public static readonly Text NotOnPlot = new("lands.not-on-plot", "[Guild] Tens de estar no terreno da tua Guild.", "[Guild] You have to be on your Guild's plot.");
        public static readonly Text NoRoom = new("lands.no-room", "[Guild] Não podes construir aí.", "[Guild] You cannot build there.");
        public static readonly Text HouseFirst = new("lands.house-first", "[Guild] Primeiro tens de construir a casa da Guild.", "[Guild] The Guild house has to be built first.");
        public static readonly Text AlreadyBuilt = new("lands.already-built", "[Guild] O terreno já tem um edifício desses.", "[Guild] The plot already has such a building.");
        public static readonly Text AltarOneByOne = new("lands.altar-one-by-one", "[Guild] O altar ergue-se um nível de cada vez.", "[Guild] The altar is raised one level at a time.");
        public static readonly Text AltarNeedsLevel = new("lands.altar-needs-level", "[Guild] A Guild tem de subir de nível antes de voltar a erguer o altar.", "[Guild] The Guild has to gain a level before the altar is raised again.");
        public static readonly Text TooMany = new("lands.too-many", "[Guild] O terreno não aceita mais decorações.", "[Guild] The plot takes no more decorations.");
        public static readonly Text NoMaterials = new("lands.no-materials", "[Guild] Faltam-te materiais.", "[Guild] You are missing materials.");
        public static readonly Text SmithAsks = new("lands.smith-asks",
            "[Guild] O ferreiro da Guild tem {0} % de hipóteses e cobra {1} yang. Se falhar, a peça é destruída.",
            "[Guild] The Guild's smith has a {0} % chance and asks {1} yang. If it fails, the piece is destroyed.");
        public static readonly Text SmithAsksMember = new("lands.smith-asks-member",
            "[Guild] O ferreiro da tua Guild tem {0} % de hipóteses e cobra-te {1} yang. Se falhar, a peça é destruída.",
            "[Guild] Your Guild's smith has a {0} % chance and asks you {1} yang. If it fails, the piece is destroyed.");
        public static readonly Text SmithNotHisKind = new("lands.smith-not-his-kind",
            "[Guild] Este ferreiro não trabalha este tipo de peça.", "[Guild] This smith does not work this kind of piece.");
        public static readonly Text SmithGone = new("lands.smith-gone", "[Guild] O ferreiro já se foi.", "[Guild] The smith is gone.");
        public static readonly Text AlchemistOffer = new("lands.alchemist-offer",
            "O alquimista funde {0} unidades de {1} em {2}.", "The alchemist smelts {0} {1} into {2}.");
        public static readonly Text AlchemistTerms = new("lands.alchemist-terms",
            "{0} % de hipóteses, por {1} yang. Se falhar, perde-se tudo.", "A {0} % chance, for {1} yang. If it fails, all is lost.");
        public static readonly Text AlchemistNeedsStone = new("lands.alchemist-needs-stone",
            "É preciso uma Pedra Espiritual, que se gasta.", "A Spirit Stone is needed, and it is used up.");
        public static readonly Text AlchemistYes = new("lands.alchemist-yes", "Sim", "Yes");
        public static readonly Text AlchemistNo = new("lands.alchemist-no", "Não", "No");
        public static readonly Text AlchemistPickStone = new("lands.alchemist-pick-stone",
            "Escolhe a Pedra Espiritual na mochila. Uma pedra no primeiro lugar da mochila não pode ser escolhida: muda-a de lugar.",
            "Pick the Spirit Stone in your bag. A stone in the first place of the bag cannot be picked: move it.");
        public static readonly Text AlchemistNoStonePicked = new("lands.alchemist-no-stone-picked",
            "Não escolheste uma Pedra Espiritual. Nada foi gasto.", "You picked no Spirit Stone. Nothing was spent.");
        public static readonly Text AlchemistSucceeded = new("lands.alchemist-succeeded",
            "A fundição resultou: recebeste {0}.", "The smelting worked: you got {0}.");
        public static readonly Text AlchemistFailed = new("lands.alchemist-failed",
            "A fundição falhou.", "The smelting failed.");
        public static readonly Text AlchemistGone = new("lands.alchemist-gone", "[Guild] O alquimista já se foi.", "[Guild] The alchemist is gone.");
        public static readonly Text AlchemistOreMoved = new("lands.alchemist-ore-moved",
            "[Guild] O minério mudou de lugar. Nada foi gasto.", "[Guild] The ore was moved. Nothing was spent.");
        public static readonly Text AlchemistAgain = new("lands.alchemist-again", "[Guild] As condições mudaram. Tenta outra vez.", "[Guild] The terms changed. Try again.");
        public static readonly Text OreButton = new("lands.ore-button", "Trocar o minério", "Change the ore");
        public static readonly Text OreOffer = new("lands.ore-offer",
            "Trocar o minério do alquimista custa {0} yang. Que minério deve trabalhar?",
            "Changing the alchemist's ore costs {0} yang. Which ore is he to work?");
        public static readonly Text OreActive = new("lands.ore-active", "{0} (já ativo)", "{0} (already active)");
        public static readonly Text OreAlready = new("lands.ore-already", "Esse minério já está ativo.", "That ore is already active.");
        public static readonly Text OreAsk = new("lands.ore-ask",
            "Pagas {0} yang e o alquimista passa a trabalhar {1}. Confirmas?",
            "You pay {0} yang and the alchemist works {1} from now on. Confirm?");
        public static readonly Text OreChanged = new("lands.ore-changed", "[Guild] O alquimista trabalha agora outro minério.",
            "[Guild] The alchemist now works another ore.");
        public static readonly Text OreNotChanged = new("lands.ore-not-changed", "[Guild] O minério não foi trocado. Tenta outra vez.",
            "[Guild] The ore was not changed. Try again.");
        public static readonly Text BuildTryAgain = new("lands.build-try-again", "[Guild] O edifício não foi construído. Tenta outra vez.", "[Guild] The building was not built. Try again.");
    }
}
