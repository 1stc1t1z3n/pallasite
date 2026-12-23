using Pallasite.API;

namespace Pallasite.Game;

public static partial class Texts
{
    /// <summary>The PvP modes (/pkmode)</summary>
    public static class PvpModes
    {
        public static readonly Text TooLow = new("pkmode.too-low",
            "Só podes escolher um modo de PvP a partir do nível {0}.",
            "You can choose a PvP mode from level {0}.");
    }
}
