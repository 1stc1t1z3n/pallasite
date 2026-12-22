using Pallasite.API;

namespace Pallasite.Game;

public static partial class Texts
{
    /// <summary>Sorting the bag (S2-67)</summary>
    public static class BagSort
    {
        public static readonly Text Busy = new("bag-sort.busy",
            "Não podes organizar a mochila agora: fecha primeiro a troca, a loja ou a janela aberta e espera que os itens fiquem livres.",
            "You cannot sort the bag now: close the trade, shop or window that is open first, and wait until the items are free.");

        public static readonly Text TooFast = new("bag-sort.too-fast",
            "Espera uns segundos antes de organizar a mochila outra vez.",
            "Wait a few seconds before sorting the bag again.");
    }
}
