using Pallasite.API;

namespace Pallasite.Game;

public static partial class Texts
{
    /// <summary>Trades between players</summary>
    public static class Trade
    {
        public static readonly Text StillSaving = new("trade.still-saving",
            "A troca ainda está a ser guardada. Tenta outra vez daqui a pouco.",
            "The trade is still being saved. Try again in a moment.");
    }
}
