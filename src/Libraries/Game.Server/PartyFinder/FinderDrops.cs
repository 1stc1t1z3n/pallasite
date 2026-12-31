using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Players;
using Pallasite.Game.Services;
using Pallasite.API.Game.Types.Monsters;
using Pallasite.Game.PlayerUtils;


namespace Pallasite.Game.PartyFinding;

/// <summary>A row of the drops of a target as it goes in a packet (docs/design/social/party-finder.md, section 6): the chance is in millionths of 1 %</summary>
/// <param name="Rule">0 each, 1 one of these, 2 from a level (<paramref name="FromLevel"/>)</param>
internal readonly record struct FinderDropRow(uint Monster, uint Item, uint Count, uint Chance, byte Rule, byte FromLevel);

/// <summary>The drops of a target for a player of one level: parts of at most <see cref="FinderDropList.RowsPerPart"/> rows</summary>
/// <param name="Cut">Rows left out because the target has more than <see cref="FinderDropList.MaxRows"/></param>
internal sealed record FinderDrops(ushort Target, byte Level, IReadOnlyList<FinderDropRow[]> Parts, int Cut);

internal static class FinderDropList
{
    public const int RowsPerPart = 200, MaxParts = 8, MaxRows = RowsPerPart * MaxParts;

    /// <summary>
    /// The rows of <see cref="DropChances.Rows"/> in the order the window shows them: the prize and the monsters in the order given, then what the
    /// class can use, then by the type of the item, then the likelier first. The items have no rarity in the data. More than
    /// <see cref="MaxRows"/> are cut from the end.
    /// </summary>
    public static FinderDrops Build(ushort target, byte level, byte playerClass, IEnumerable<DropRow> rows, Func<uint, ItemData?> item, bool lycan = false)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(item);
        var mine = ClassFlags(playerClass); // the flags of the items that are not for this class or this sex
        var rules = ClassRules.Of(((EPlayerClassGendered)playerClass).GetClass());
        var list = rows.Select(r => (Row: r, Item: item(r.Item)))
            .OrderBy(r => r.Row.Monster ?? 0)
            .ThenBy(r => r.Item is { } i && ((i.AntiFlags & mine) != 0 || !rules.CanUse(i.AntiFlags, i.Type, i.Subtype, lycan)) ? 1 : 0) // what the class can use first
            .ThenBy(r => r.Item?.Type ?? byte.MaxValue)
            .ThenByDescending(r => r.Row.Chance)
            .ThenBy(r => r.Row.Item)
            .Select(r => Pack(r.Row))
            .ToList();
        var cut = Math.Max(0, list.Count - MaxRows);
        var parts = list.Take(MaxRows).Chunk(RowsPerPart).ToList();
        return new FinderDrops(target, level, parts, cut);
    }

    private static FinderDropRow Pack(DropRow row) => new(row.Monster ?? 0, row.Item, row.Count, (uint)Math.Round(row.Chance * 1_000_000), row.Rule switch
    {
        "oneOf" => (byte)1,
        "fromLevel" => (byte)2,
        _ => (byte)0,
    }, (byte)Math.Min(byte.MaxValue, row.MinLevel));

    /// <summary>The anti flags that keep an item from this class: the other three classes, and the other sex</summary>
    internal static uint ClassFlags(byte playerClass)
    {
        var look = (EPlayerClassGendered)playerClass;
        var female = look.GetGender() == EPlayerGender.FEMALE;
        return (uint)(ClassRules.Of(look.GetClass()).AntiFlag | (female ? EAntiFlags.FEMALE : EAntiFlags.MALE));
    }
}
