using Pallasite.API.Core.Models;

namespace Pallasite.Game.PlayerUtils;

/// <summary>The Sun and Moon elixirs (docs/design/items/auto-elixirs.md): which they are, and what the client reads of them. The only place that knows the layout</summary>
internal static class AutoElixirs
{
    /// <summary>The sockets: on (1 or 0), the amount used (counting up) and the whole charge. The client shows what is left, in percent</summary>
    public const int ON = 0, USED = 1, TOTAL = 2;

    /// <summary>The affect rows the client draws the status icon by, and for how long they are told to last</summary>
    public const uint LIFE_AFFECT = 534, SP_AFFECT = 535;

    public const int ROW_SECONDS = 1_892_160_000;

    /// <summary>True: it gives life (Sun); false: SP (Moon); null: not an elixir. Their kind in the item table is shared with much else, so by number</summary>
    public static bool? GivesLife(uint item) => item switch
    {
        >= 39037 and <= 39039 or >= 72723 and <= 72726 or 76021 or 76022 => true,
        >= 39040 and <= 39042 or >= 72727 and <= 72730 or 76004 or 76005 => false,
        _ => null,
    };

    /// <summary>The largest sizes, which also add 1 % to the maximum they fill</summary>
    public static bool IsLargest(uint item) => item is 72726 or 72730;

    public static bool IsOn(ItemInstance item) => item.Sockets[ON] == 1 && GivesLife(item.ItemId) is not null;
}
