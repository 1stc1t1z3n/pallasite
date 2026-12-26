using Pallasite.API;

namespace Pallasite.Game;

public static partial class Texts
{
    /// <summary>NPC shops</summary>
    public static class Shops
    {
        /// <summary>The button of an NPC shop when the NPC has more than one thing to offer</summary>
        public static readonly Text ButtonName = new("shops.button-name", "Loja", "Shop");

        /// <summary>A sale to an NPC that the item's own rules refuse (bound to its owner, or not for sale)</summary>
        public static readonly Text CannotSell = new("shops.cannot-sell",
            "{0} não pode ser vendido a um NPC.",
            "{0} cannot be sold to an NPC.");

        public static readonly Text SellItemInUse = new("shops.sell-item-in-use",
            "{0} está em uso e não pode ser vendido agora.",
            "{0} is in use and cannot be sold now.");

        public static readonly Text SellTooMuchYang = new("shops.sell-too-much-yang",
            "Não podes vender: ficarias com mais de 2.000.000.000 de yang.",
            "You cannot sell: you would have more than 2,000,000,000 yang.");
    }
}
