using Pallasite.API;

namespace Pallasite.Game;

public static partial class Texts
{
    /// <summary>Sorting the bag (S2-67)</summary>
    public static class BagSort
    {
        public static readonly Text Busy = new("bag-sort.busy",
            "Fecha a troca, a loja ou a janela aberta antes de organizar a mochila.",
            "Close the open trade, shop or window before sorting the bag.");

        public static readonly Text TooFast = new("bag-sort.too-fast",
            "Espera uns segundos antes de organizar a mochila outra vez.",
            "Wait a few seconds before sorting the bag again.");
    }
}
