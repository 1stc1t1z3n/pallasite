using Pallasite.API;

namespace Pallasite.Game;

public static partial class Texts
{
    /// <summary>Items: equipping, picking up, dropping, potions and the bonus scrolls</summary>
    public static class Items
    {
        public static readonly Text SpecialNotAfterAttack = new("items.special-not-after-attack",
            "Não podes equipar este item logo a seguir a atacar.",
            "You cannot put this item on right after attacking.");

        public static readonly Text SpecialSame = new("items.special-same",
            "Já tens este item equipado.",
            "You are already wearing this item.");

        public static readonly Text SpecialSameKind = new("items.special-same-kind",
            "Já tens equipado um item do mesmo tipo.",
            "You are already wearing an item of the same kind.");

        public static readonly Text SpecialAboutToEnd = new("items.special-about-to-end",
            "{0} acaba dentro de {1} minuto(s).",
            "{0} runs out in {1} minute(s).");

        public static readonly Text SpecialEnded = new("items.special-ended",
            "{0} chegou ao fim.",
            "{0} has run out.");

        public static readonly Text CannotDrop = new("items.cannot-drop",
            "Este item não pode ser largado no chão.",
            "This item cannot be dropped on the ground.");

        public static readonly Text PickupTooMuchYang = new("items.pickup-too-much-yang",
            "Não podes apanhar: ficarias com mais de 2.000.000.000 de yang.",
            "You cannot pick it up: you would have more than 2,000,000,000 yang.");

        public static readonly Text EmptyBeltFirst = new("items.empty-belt-first",
            "Tira primeiro o que está no cinto.",
            "Empty the belt first.");

        public static readonly Text WeaponCostumeFirst = new("items.weapon-costume-first",
            "Tira primeiro o traje da arma.",
            "Take off the weapon costume first.");

        public static readonly Text OtherClass = new("items.other-class",
            "Este item não é para a tua classe.",
            "This item is not for your class.");

        public static readonly Text OtherSex = new("items.other-sex",
            "Este item não é para o teu sexo.",
            "This item is not for your sex.");

        public static readonly Text LevelTooLow = new("items.level-too-low",
            "O teu nível é baixo demais para este item.",
            "Your level is too low for this item.");

        public static readonly Text StatsTooLow = new("items.stats-too-low",
            "Os teus atributos são baixos demais para este item.",
            "Your stats are too low for this item.");

        public static readonly Text PlaceTaken = new("items.place-taken",
            "Já tens um item equipado nesse lugar.",
            "You are already wearing an item there.");

        public static readonly Text NoRoomThere = new("items.no-room-there",
            "O item não cabe nesse lugar.",
            "The item does not fit there.");

        public static readonly Text UnequipInventoryFull = new("items.unequip-inventory-full",
            "Não podes tirar o item: o inventário está cheio.",
            "You cannot take the item off: your inventory is full.");

        public static readonly Text SwapInventoryFull = new("items.swap-inventory-full",
            "Não podes trocar o item: o inventário está cheio.",
            "You cannot swap the item: your inventory is full.");

        public static readonly Text ScrollNotHere = new("items.scroll-not-here",
            "O pergaminho não funciona aqui.",
            "The scroll does not work here.");

        public static readonly Text ScrollCannotMark = new("items.scroll-cannot-mark",
            "Este pergaminho não pode ser marcado.",
            "This scroll cannot be marked.");

        public static readonly Text ScrollMarked = new("items.scroll-marked",
            "Marcaste este lugar no pergaminho. Usa-o outra vez para voltar.",
            "You marked this place on the scroll. Use it again to come back.");

        public static readonly Text ScrollNoRoom = new("items.scroll-no-room",
            "Não tens espaço no inventário para separar um pergaminho.",
            "You have no room in your inventory to split off a scroll.");

        public static readonly Text ScrollMarkGone = new("items.scroll-mark-gone",
            "O lugar marcado já não existe: a marca foi apagada.",
            "The marked place no longer exists: the mark was cleared.");

        public static readonly Text NoEffectYet = new("items.no-effect-yet",
            "Este item ainda não faz nada neste servidor e não foi gasto.",
            "This item does nothing on this server yet, and it was not used up.");

        public static readonly Text ItemOnItself = new("items.on-itself",
            "Um item não pode ser usado nele próprio.",
            "An item cannot be used on itself.");

        public static readonly Text ItemInUse = new("items.in-use",
            "Esse item está ocupado (troca, loja ou janela aberta): nada foi gasto.",
            "That item is busy (trade, shop or open window): nothing was used up.");

        public static readonly Text TakeOffFirst = new("items.take-off-first",
            "Tira primeiro o item do corpo: nada foi gasto.",
            "Take the item off first: nothing was used up.");

        public static readonly Text CloseShopFirst = new("items.close-shop-first",
            "Fecha primeiro a tua loja: nada foi gasto.",
            "Close your shop first: nothing was used up.");

        public static readonly Text NoUseAlone = new("items.no-use-alone",
            "Este item não se usa sozinho: nada foi gasto.",
            "This item has no use on its own: nothing was used up.");

        public static readonly Text CapeNotHere = new("items.cape-not-here",
            "Não podes usar a Capa de Bravura aqui.",
            "You cannot use the Bravery Cape here.");

        public static readonly Text DyeHairStyleOn = new("items.dye-hair-style-on",
            "Tira primeiro o penteado: nada foi gasto.",
            "Take off the hair style first: nothing was used up.");

        /// <summary>{0}: the level from which the hair takes a dye again</summary>
        public static readonly Text DyeTooSoon = new("items.dye-too-soon",
            "Só podes voltar a pintar o cabelo no nível {0}.",
            "You can dye your hair again at level {0}.");

        public static readonly Text FlagNotNow = new("items.flag-not-now",
            "Não podes levantar a bandeira branca no meio de uma luta com jogadores, num duelo, numa guerra ou numa troca.",
            "You cannot raise the white flag in a fight with players, in a duel, in a war or in a trade.");

        public static readonly Text FlagWait = new("items.flag-wait",
            "Espera {0} s para voltar a levantar a bandeira.",
            "Wait {0} s before you raise the flag again.");

        public static readonly Text EffectAlreadyActive = new("items.effect-already-active",
            "Este efeito já está ativo.",
            "This effect is already active.");

        public static readonly Text NotYours = new("items.not-yours",
            "Este item não é teu.",
            "This item is not yours.");

        public static readonly Text InventoryFull = new("items.inventory-full",
            "Não tens espaço no inventário.",
            "You have no room in your inventory.");

        /// <summary>{0}: how many, {1}: the item</summary>
        public static readonly Text PickedUp = new("items.picked-up",
            "Apanhaste {0}x {1}.",
            "You picked up {0}x {1}.");

        public static readonly Text PickedUpPartly = new("items.picked-up-partly",
            "Apanhaste {0}x {1}; o resto ficou no chão porque não cabe no inventário.",
            "You picked up {0}x {1}; the rest stays on the ground because it does not fit in your bag.");

        public static readonly Text UnknownItem = new("items.unknown",
            "Desconhecido",
            "Unknown");

        public static readonly Text DroppingTooFast = new("items.dropping-too-fast",
            "Estás a largar itens depressa demais.",
            "You are dropping items too fast.");

        public static readonly Text BonusesLocked = new("items.bonuses-locked",
            "Os bónus deste item não podem ser alterados.",
            "The bonuses of this item cannot be changed.");

        public static readonly Text UpToLevel40Only = new("items.up-to-level-40",
            "Este item só funciona em armas e armaduras até ao nível 40.",
            "This item only works on weapons and armour up to level 40.");

        public static readonly Text NoMoreRareBonuses = new("items.no-more-rare-bonuses",
            "Já não se podem juntar mais bónus raros a este item.",
            "No more rare bonuses can be added to this item.");

        public static readonly Text NoRareBonusToChange = new("items.no-rare-bonus-to-change",
            "Este item não tem nenhum bónus raro para mudar.",
            "This item has no rare bonus to change.");

        public static readonly Text NoBonusToChange = new("items.no-bonus-to-change",
            "Este item não tem nenhum bónus para mudar.",
            "This item has no bonus to change.");

        public static readonly Text NoMoreBonuses = new("items.no-more-bonuses",
            "Já não se podem juntar mais bónus com este item.",
            "No more bonuses can be added with this item.");

        public static readonly Text AddBonusesFirst = new("items.add-bonuses-first",
            "Junta primeiro bónus com o outro item.",
            "Add bonuses with the other item first.");

        public static readonly Text RareBonusAdded = new("items.rare-bonus-added",
            "Foi juntado um bónus raro.",
            "A rare bonus was added.");

        public static readonly Text RareBonusesChanged = new("items.rare-bonuses-changed",
            "Os bónus raros foram mudados.",
            "The rare bonuses were changed.");

        public static readonly Text BonusesChanged = new("items.bonuses-changed",
            "Os bónus foram mudados.",
            "The bonuses were changed.");

        public static readonly Text BonusAdded = new("items.bonus-added",
            "Foi juntado um bónus.",
            "A bonus was added.");

        public static readonly Text BonusNotAdded = new("items.bonus-not-added",
            "Não foi possível juntar o bónus.",
            "The bonus could not be added.");

        public static readonly Text ElixirOn = new("items.elixir-on", "Elixir ligado.", "Elixir switched on.");

        public static readonly Text ElixirOff = new("items.elixir-off", "Elixir desligado.", "Elixir switched off.");

        public static readonly Text ElixirOffInMatch = new("items.elixir-off-in-match",
            "O elixir foi desligado: num combate de arena não se bebe nada.",
            "The elixir was switched off: nothing is drunk in an arena match.");

        public static readonly Text ElixirNoRoom = new("items.elixir-no-room",
            "Precisas de um espaço livre para separar um elixir.",
            "You need a free space to set one elixir apart.");

        public static readonly Text CompassNothing = new("items.compass-nothing",
            "A bússola não encontra nenhuma pedra Metin neste mapa.",
            "The compass finds no Metin stone on this map.");

        public static readonly Text FruitAtTop = new("items.fruit-at-top",
            "Já tens a patente mais alta.",
            "You already have the highest rank.");

        public static readonly Text FruitWait = new("items.fruit-wait",
            "Só podes comer outro fruto daqui a {0} minutos.",
            "You can eat another fruit in {0} minutes.");

        public static readonly Text BookNeedsLevel = new("items.book-needs-level",
            "Precisas do nível {0} para ler este livro.",
            "You need level {0} to read this book.");

        public static readonly Text NoStoneToTake = new("items.no-stone-to-take",
            "Não há nenhuma pedra para tirar deste item.",
            "There is no stone to take out of this item.");

        public static readonly Text StonesTaken = new("items.stones-taken",
            "A pedra voltou para o teu inventário.",
            "The stone is back in your bag.");

        public static readonly Text NoBrokenStone = new("items.no-broken-stone",
            "Não há nenhuma pedra partida para limpar neste item.",
            "There is no broken stone to clean on this item.");

        public static readonly Text SocketCleaned = new("items.socket-cleaned",
            "A pedra partida foi limpa: o encaixe está livre.",
            "The broken stone was cleaned: the socket is free.");

        public static readonly Text CleansOnlySashes = new("items.cleans-only-sashes",
            "Este pergaminho só limpa faixas.",
            "This scroll only cleans sashes.");

        public static readonly Text SashNothingAbsorbed = new("items.sash-nothing-absorbed",
            "Esta faixa não absorveu nenhum item.",
            "This sash has not absorbed any item.");

        public static readonly Text SashCleaned = new("items.sash-cleaned",
            "A faixa foi limpa: pode absorver outro item.",
            "The sash was cleaned: it can absorb another item.");

        public static readonly Text ZenBeanNotNeeded = new("items.zen-bean-not-needed",
            "Só podes comer o feijão zen com os pontos de grau negativos.",
            "You can only eat the Zen Bean while your rank points are negative.");

        /// <summary>{0}: rank points given back</summary>
        public static readonly Text ZenBeanEaten = new("items.zen-bean-eaten",
            "Recuperaste {0} pontos de grau.",
            "You got back {0} rank points.");
    }
}
