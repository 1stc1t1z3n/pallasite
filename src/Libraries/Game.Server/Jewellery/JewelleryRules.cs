using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Items;
using Pallasite.Game.PlayerUtils;

namespace Pallasite.Game.Jewellery;

/// <summary>
/// The numbers of refined ore in jewellery (docs/design/items/ore-in-jewellery.md). A piece keeps them in its three sockets: places filled (0 to 3), places open
/// (0 to 3), seconds left of the newest ore.
/// </summary>
internal static class JewelleryRules
{
    internal const int Places = 3, OpenChance = 50;

    /// <summary>The item data's use subtypes of the diamond that opens a place and of an ore that goes into one</summary>
    internal const byte UseOpenPlace = 20, UseOre = 21;

    /// <summary>The chance, in percent, of the ore that would be the <paramref name="place"/>th (1 to 3)</summary>
    internal static int OreChance(int place) => place switch { 1 => 90, 2 => 80, _ => 70 };

    /// <summary>The time of the newest ore of a piece with <paramref name="filled"/> ores, in seconds</summary>
    internal static int Seconds(int filled) => filled switch { 1 => 24 * 3600, 2 => 12 * 3600, 3 => 6 * 3600, _ => 0 };

    /// <summary>What a fixed bonus of <paramref name="value"/> gains with <paramref name="filled"/> ores: 10, 20 or 40 %, cut down, at least 1 an ore</summary>
    internal static int Extra(int value, int filled) =>
        value <= 0 || filled <= 0 ? 0 : (int)Math.Max((long)value * filled switch { 1 => 10, 2 => 20, _ => 40 } / 100, Math.Min(filled, Places));

    /// <summary>
    /// The three socket values of a piece. False when the server's own writes could not have made them (more places filled than open, more than 3, a time
    /// above that of the ore, or a time and no ore): they then read as none
    /// </summary>
    internal static bool Read(int[] sockets, out int filled, out int open, out int left)
    {
        (filled, open, left) = (sockets[0], sockets[1], sockets[2]);
        if (filled >= 0 && open >= filled && open <= Places && (filled == 0 ? left == 0 : left > 0 && left <= Seconds(filled))) return true;
        (filled, open, left) = (0, 0, 0);
        return false;
    }

    /// <summary><paramref name="seconds"/> of wearing: at the end of the time one ore goes and the next starts with its full time</summary>
    internal static (int Filled, int Left) Run(int filled, int left, long seconds)
    {
        while (filled > 0 && seconds >= left)
        {
            seconds -= Math.Max(left, 0);
            left = Seconds(--filled);
        }

        return (filled, filled > 0 ? left - (int)seconds : 0);
    }

    internal static bool IsJewellery(ItemData? proto) => proto is not null && ((EWearFlags)proto.WearFlags & MetinStones.ACCESSORIES) != 0;

    /// <summary>A piece with a time limit keeps its end in the sockets the ores would use: it takes none</summary>
    internal static bool Takes(ItemData? proto)
    {
        if (!IsJewellery(proto)) return false;
        foreach (var limit in proto!.Limits) // no LINQ: asked every second for a worn piece
        {
            if ((ELimitType)limit.Type is ELimitType.REAL_TIME or ELimitType.REAL_TIME_START_FIRST_USE or ELimitType.TIMER_BASED_ON_WEAR) return false;
        }

        return true;
    }
}
