using Pallasite.API;

namespace Pallasite.Game;

public static partial class Texts
{
    /// <summary>Private shops and their search</summary>
    public static class PrivateShops
    {
        public static readonly Text SearchNotAvailable = new("private-shop.not-available",
            "A pesquisa de lojas privadas ainda não está disponível.",
            "The private shop search is not available yet.");

        public static readonly Text Level = new("private-shop.level",
            "Só podes abrir uma loja a partir do nível {0}.",
            "You can open a shop from level {0}.");

        public static readonly Text ArmourOn = new("private-shop.armour-on",
            "Tira a armadura do corpo para abrir uma loja.",
            "Take off your body armour to open a shop.");

        public static readonly Text NotHere = new("private-shop.not-here",
            "Só podes abrir uma loja na zona segura de uma aldeia.",
            "You can only open a shop in the safe zone of a village.");

        public static readonly Text TooNear = new("private-shop.too-near",
            "Estás demasiado perto de um NPC ou de outra loja. Afasta-te pelo menos {0} unidades.",
            "You are too close to an NPC or another shop. Move at least {0} units away.");

        public static readonly Text CannotOpen = new("private-shop.cannot-open",
            "Não podes abrir uma loja agora.",
            "You cannot open a shop now.");

        public static readonly Text DaysUnavailable = new("private-shop.days",
            "As lojas que ficam abertas offline ainda não estão disponíveis.",
            "Shops that stay open offline are not available yet.");

        public static readonly Text ChequeUnavailable = new("private-shop.cheque",
            "Os preços em cheques ainda não estão disponíveis.",
            "Prices in cheques are not available yet.");

        public static readonly Text BadItemCount = new("private-shop.item-count",
            "Uma loja tem de ter entre 1 e {0} itens.",
            "A shop must have between 1 and {0} items.");

        public static readonly Text BadSign = new("private-shop.sign",
            "O nome da loja não é válido: usa até 32 caracteres, sem códigos de texto.",
            "The shop name is not valid: use up to 32 characters, with no text codes.");

        public static readonly Text NeedsItem = new("private-shop.needs-item",
            "Precisas de um item especial para abrir uma loja.",
            "You need a special item to open a shop.");

        public static readonly Text BadItem = new("private-shop.bad-item",
            "A loja tem um item que não está no teu inventário.",
            "The shop has an item that is not in your inventory.");

        public static readonly Text ItemHeld = new("private-shop.item-held",
            "Um dos itens está em uso e não pode ser vendido agora.",
            "One of the items is in use and cannot be sold now.");

        public static readonly Text ItemNotAllowed = new("private-shop.item-not-allowed",
            "Um dos itens não pode ser vendido numa loja.",
            "One of the items cannot be sold in a shop.");

        public static readonly Text BadPrice = new("private-shop.price",
            "Cada item precisa de um preço válido, acima de 0 e abaixo do limite de yang.",
            "Each item needs a valid price, above 0 and below the yang limit.");

        public static readonly Text TooRich = new("private-shop.too-rich",
            "Com estes preços ficarias com demasiado yang.",
            "With these prices you would hold too much yang.");

        public static readonly Text TooFast = new("private-shop.too-fast",
            "Estás a abrir lojas depressa de mais. Espera um pouco.",
            "You are opening shops too fast. Wait a moment.");

        public static readonly Text TooFar = new("private-shop.too-far",
            "Estás demasiado longe da loja.",
            "You are too far from the shop.");

        public static readonly Text CantBuyNow = new("private-shop.cant-buy",
            "Não podes comprar este item agora.",
            "You cannot buy this item now.");

        public static readonly Text Changed = new("private-shop.changed",
            "A loja mudou. Abre-a outra vez para veres os preços de agora.",
            "The shop changed. Open it again to see the current prices.");

        public static readonly Text Sold = new("private-shop.sold",
            "Vendeste um item por {0} yang.",
            "You sold an item for {0} yang.");

        public static readonly Text Bought = new("private-shop.bought",
            "Compraste um item por {0} yang.",
            "You bought an item for {0} yang.");

        public static readonly Text SoldOut = new("private-shop.sold-out",
            "Vendeste tudo: a loja fechou.",
            "You sold everything: the shop is closed.");

        public static readonly Text ClosedUnsafe = new("private-shop.closed-unsafe",
            "A loja fechou porque os itens mudaram.",
            "The shop closed because the items changed.");

        public static readonly Text StorageOpen = new("private-shop.storage-open",
            "Fecha o armazém antes de visitar uma loja.",
            "Close the storage before visiting a shop.");
    }
}
