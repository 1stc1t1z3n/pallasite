using Pallasite.API;

namespace Pallasite.Game;

public static partial class Texts
{
    /// <summary>NPC shops</summary>
    public static class Shops
    {
        /// <summary>The button of an NPC shop when the NPC has more than one thing to offer</summary>
        public static readonly Text ButtonName = new("shops.button-name", "Loja", "Shop");

        public static readonly Text SellTooMuchYang = new("shops.sell-too-much-yang",
            "Não podes vender: ficarias com mais de 2.000.000.000 de yang.",
            "You cannot sell: you would have more than 2,000,000,000 yang.");
    }
}
