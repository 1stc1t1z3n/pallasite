using Pallasite.API;

namespace Pallasite.Game;

public static partial class Texts
{
    /// <summary>Boxes with prizes (S2-68)</summary>
    public static class Boxes
    {
        public static readonly Text NoSpace = new("boxes.no-space",
            "Não tens espaço na mochila para o maior prémio desta caixa.",
            "You have no room in the bag for the biggest prize of this box.");

        public static readonly Text NeedsKey = new("boxes.needs-key",
            "Precisas de uma chave: arrasta-a para cima da caixa.",
            "You need a key: drag it onto the chest.");

        public static readonly Text WrongKey = new("boxes.wrong-key",
            "Esta chave não abre isso.",
            "This key does not open that.");

        public static readonly Text NotWhileTrading = new("boxes.not-while-trading",
            "Não podes abrir a caixa durante uma troca.",
            "You cannot open the chest during a trade.");

        public static readonly Text TooMuchYang = new("boxes.too-much-yang",
            "Não podes abrir a caixa: ficarias com yang a mais.",
            "You cannot open the box: you would end with too much yang.");

        /// <summary>{0}: how many, {1}: the item</summary>
        public static readonly Text GotItem = new("boxes.got-item",
            "Recebeste {0}x {1}.",
            "You received {0}x {1}.");

        /// <summary>{0}: how much</summary>
        public static readonly Text GotYang = new("boxes.got-yang",
            "Recebeste {0} yang.",
            "You received {0} yang.");

        /// <summary>{0}: how much</summary>
        public static readonly Text GotExperience = new("boxes.got-experience",
            "Recebeste {0} de experiência.",
            "You received {0} experience.");
    }
}
