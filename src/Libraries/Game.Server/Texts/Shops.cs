using Pallasite.API;

namespace Pallasite.Game;

public static partial class Texts
{
    /// <summary>NPC shops</summary>
    public static class Shops
    {
        public static readonly Text SellTooMuchYang = new("shops.sell-too-much-yang",
            "Não podes vender: ficarias com mais de 2.000.000.000 de yang.",
            "You cannot sell: you would have more than 2,000,000,000 yang.");
    }
}
