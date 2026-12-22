using Pallasite.API;

namespace Pallasite.Game;

public static partial class Texts
{
    /// <summary>Upgrading items (the blacksmith and the scrolls), metin stones and the sash window</summary>
    public static class Upgrade
    {
        public static readonly Text Mismatch = new("upgrade.mismatch",
            "O pedido não corresponde à melhoria que foi mostrada.",
            "The request does not match the upgrade that was shown.");

        public static readonly Text ValuesChanged = new("upgrade.values-changed",
            "Os valores da melhoria mudaram. Mostra o item outra vez.",
            "The upgrade values changed. Show the item again.");

        public static readonly Text NotEnoughYangFor = new("upgrade.not-enough-yang-for",
            "Não tens yang suficiente: a melhoria custa {0}.",
            "Not enough yang: the upgrade costs {0}.");

        public static readonly Text MissingMaterials = new("upgrade.missing-materials",
            "Faltam materiais: {0}x {1}.",
            "Missing materials: {0}x {1}.");

        public static readonly Text NotSaved = new("upgrade.not-saved",
            "Não foi possível gravar a melhoria. Nada foi cobrado.",
            "The upgrade could not be saved. Nothing was charged.");

        public static readonly Text Succeeded = new("upgrade.succeeded",
            "A melhoria correu bem: {0}.",
            "Upgrade succeeded: {0}.");

        public static readonly Text Destroyed = new("upgrade.destroyed",
            "A melhoria falhou e o item foi destruído.",
            "The upgrade failed and the item was destroyed.");

        public static readonly Text Downgraded = new("upgrade.downgraded",
            "A melhoria falhou e o item desceu um nível: {0}.",
            "The upgrade failed and the item lost a level: {0}.");

        public static readonly Text Failed = new("upgrade.failed",
            "A melhoria falhou. O item ficou como estava.",
            "The upgrade failed. The item is unchanged.");

        public static readonly Text Disabled = new("upgrade.disabled",
            "A melhoria de itens está desligada neste servidor.",
            "Item upgrades are disabled on this server.");

        public static readonly Text Busy = new("upgrade.busy",
            "Não podes melhorar itens durante uma troca, com a janela da faixa aberta ou a mudar de mapa.",
            "You cannot upgrade items while trading, with the sash window open or while changing map.");

        public static readonly Text BlacksmithTooFar = new("upgrade.blacksmith-too-far",
            "O ferreiro está longe demais.",
            "The blacksmith is too far away.");

        public static readonly Text ItemMoved = new("upgrade.item-moved",
            "O item mudou de sítio. Mostra-o outra vez.",
            "The item has moved. Show it again.");

        public static readonly Text ItemUnavailable = new("upgrade.item-unavailable",
            "Este item não está disponível agora (em troca, na janela da faixa, expirado ou a ser gravado).",
            "This item is not available right now (in a trade, in the sash window, expired or being saved).");

        public static readonly Text OneAtATime = new("upgrade.one-at-a-time",
            "Só podes melhorar um item de cada vez. Separa a pilha primeiro.",
            "You can only upgrade one item at a time. Split the stack first.");

        public static readonly Text MaxLevel = new("upgrade.max-level",
            "Este item já está no nível máximo ou não pode ser melhorado.",
            "This item is already at the maximum level or cannot be upgraded.");

        public static readonly Text NotHere = new("upgrade.not-here",
            "Este item não pode ser melhorado aqui.",
            "This item cannot be upgraded here.");

        public static readonly Text ScrollWrongLevel = new("upgrade.scroll-wrong-level",
            "Este pergaminho não funciona neste nível de melhoria.",
            "This scroll does not work at this upgrade level.");

        public static readonly Text StoneNotThisArmour = new("upgrade.stone-not-this-armour",
            "Esta pedra não pode ser colocada nesta armadura.",
            "This stone cannot be put in this armour.");

        public static readonly Text StoneNotWeapon = new("upgrade.stone-not-weapon",
            "Esta pedra não pode ser colocada numa arma.",
            "This stone cannot be put in a weapon.");

        public static readonly Text NoStoneSocket = new("upgrade.no-stone-socket",
            "Este item não tem ranhura para pedras.",
            "This item has no socket for stones.");

        public static readonly Text StoneSameKind = new("upgrade.stone-same-kind",
            "Este item já tem uma pedra deste tipo.",
            "This item already has a stone of this kind.");

        public static readonly Text NoFreeSocket = new("upgrade.no-free-socket",
            "Este item não tem nenhuma ranhura livre.",
            "This item has no free socket.");

        public static readonly Text StoneInserted = new("upgrade.stone-inserted",
            "A pedra foi colocada na ranhura.",
            "The stone was put in the socket.");

        public static readonly Text StoneBroke = new("upgrade.stone-broke",
            "A pedra partiu-se.",
            "The stone broke.");

        public static readonly Text SashWindowOpen = new("upgrade.sash-window-open",
            "A janela da faixa já está aberta.",
            "The sash window is already open.");

        public static readonly Text NotEnoughYang = new("upgrade.not-enough-yang",
            "Não tens yang suficiente.",
            "You do not have enough yang.");

        public static readonly Text NewAbsorption = new("upgrade.new-absorption",
            "Nova taxa de absorção: {0}%",
            "New absorption rate: {0}%");

        public static readonly Text SashSucceeded = new("upgrade.sash-succeeded",
            "Com sucesso.",
            "Success.");

        public static readonly Text SashFailed = new("upgrade.sash-failed",
            "Falhou.",
            "Failed.");

        public static readonly Text AbsorbOnlyWeaponsArmour = new("upgrade.absorb-only-weapons-armour",
            "Só podes absorver os bónus de armas e armaduras.",
            "You can only absorb the bonuses of weapons and armour.");

        public static readonly Text SameGradeOnly = new("upgrade.same-grade-only",
            "Só podes juntar faixas do mesmo grau.",
            "You can only combine sashes of the same grade.");

        public static readonly Text MaxAbsorption = new("upgrade.max-absorption",
            "Esta faixa já tem a absorção máxima.",
            "This sash already has the maximum absorption.");

        public static readonly Text AlreadyAbsorbed = new("upgrade.already-absorbed",
            "Esta faixa já absorveu um item.",
            "This sash has already absorbed an item.");

        public static readonly Text OutcomeUnknown = new("refine.outcome-unknown",
            "Não foi possível confirmar a melhoria: ela pode ter sido gravada. Vais ser desligado; ao entrares vês o resultado.",
            "The upgrade could not be confirmed: it may have been saved. You will be disconnected; log in again to see the result.");
    }
}
