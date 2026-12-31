using Pallasite.API;

namespace Pallasite.Game;

public static partial class Texts
{
    /// <summary>Herbs into drinks (docs/design/items/potion-brewing.md)</summary>
    public static class Brewing
    {
        public static readonly Text Label = new("brewing.label", "Preparar poções", "Brew potions");
        public static readonly Text Hello = new("brewing.hello", "O que queres preparar?", "What do you want to brew?");
        public static readonly Text More = new("brewing.more", "Mais receitas", "More recipes");
        public static readonly Text Needs = new("brewing.needs", "Preciso de {0} x {1}.", "I need {0} x {1}.");
        public static readonly Text NeedsYang = new("brewing.needs-yang", "E de {0} yang.", "And {0} yang.");

        public static readonly Text MayFail = new("brewing.may-fail",
            "Pode falhar, e então perdem-se os ingredientes.", "It may fail, and then the ingredients are lost.");

        public static readonly Text One = new("brewing.one", "Preparar 1", "Brew 1");
        public static readonly Text Ten = new("brewing.ten", "Preparar 10", "Brew 10");
        public static readonly Text All = new("brewing.all", "Preparar tudo", "Brew all");

        public static readonly Text Made = new("brewing.made", "Saíram bem {0} de {1}.", "{0} of {1} came out right.");
        public static readonly Text Failed = new("brewing.failed", "Falhou. Os ingredientes perderam-se.", "It failed. The ingredients are lost.");
        public static readonly Text NotEnough = new("brewing.not-enough", "Não tens o que é preciso.", "You do not have what it takes.");
        public static readonly Text NoRoom = new("brewing.no-room", "Não tens espaço para as poções.", "You have no room for the potions.");
        public static readonly Text TooLow = new("brewing.too-low", "Volta quando tiveres o nível {0}.", "Come back when you are level {0}.");
        public static readonly Text NotYet = new("brewing.not-yet", "Ainda não te posso ensinar isso.", "I cannot teach you that yet.");

        public static readonly Text TooLowToDrink = new("brewing.too-low-to-drink",
            "Precisas do nível {0} para beber isto.", "You need level {0} to drink this.");
    }
}
