using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging;
using Pallasite.API;
using Pallasite.Game.PlayerUtils;
using Pallasite.Game.Services;

// the DI's Random: SecureRandom (crypto) in production, a seeded one in tests (S1-81)
#pragma warning disable CA5394
namespace Pallasite.Game.Drops;

/// <summary>What a result of a box is</summary>
internal enum BoxKind { Item, Yang, Experience }

/// <summary>
/// One line of a box: <paramref name="Count"/> of the item (the amount of yang or of experience) with this <paramref name="Chance"/>,
/// in whole numbers of <see cref="Scale"/> to the unit, so that 1.67 is exact (a percent for <c>pct</c>, a weight for <c>special</c>)
/// </summary>
internal readonly record struct BoxEntry(BoxKind Kind, uint Vnum, uint Count, long Chance)
{
    /// <summary>Parts to the unit of a chance: up to four decimals</summary>
    public const int Scale = 10_000;

    /// <summary>A chance in whole units (a literal like 70 lands here, not in the scaled one)</summary>
    public BoxEntry(BoxKind kind, uint vnum, uint count, uint whole) : this(kind, vnum, count, (long)whole * Scale) { }
}

/// <summary>How a box chooses: <c>special</c> gives exactly one line (the chances are weights); <c>pct</c> rolls every line on its own, the chance being a percent</summary>
internal enum BoxRule { Special, Pct }

/// <summary>The prizes of one box item (docs/design/items/item-boxes.md)</summary>
internal sealed class BoxGroup(uint boxVnum, BoxRule rule, ImmutableArray<BoxEntry> entries)
{
    public uint BoxVnum { get; } = boxVnum;
    public BoxRule Rule { get; } = rule;
    public ImmutableArray<BoxEntry> Entries { get; } = entries;

    /// <summary>The lines of one opening</summary>
    public List<BoxEntry> Roll(Random random)
    {
        ArgumentNullException.ThrowIfNull(random);
        var result = new List<BoxEntry>();
        if (Rule == BoxRule.Special)
        {
            var total = Entries.Sum(e => e.Chance);
            var pick = random.NextInt64(1, total + 1);
            foreach (var entry in Entries)
            {
                pick -= entry.Chance;
                if (pick > 0) continue;
                result.Add(entry);
                break;
            }
        }
        else
        {
            foreach (var entry in Entries)
            {
                if (random.NextInt64(1, 100L * BoxEntry.Scale + 1) <= entry.Chance) result.Add(entry);
            }
        }

        return result;
    }

    /// <summary>
    /// The result that needs the most room, so that a box is refused before it is rolled (a player cannot open again and again
    /// until a small prize falls): the largest item of a <c>special</c> group, every item of a <c>pct</c> one
    /// </summary>
    public List<BoxEntry> BiggestItems(Func<uint, int> cellsOf)
    {
        ArgumentNullException.ThrowIfNull(cellsOf);
        var items = Entries.Where(e => e.Kind == BoxKind.Item).ToList();
        if (Rule == BoxRule.Pct || items.Count == 0) return items;
        return [items.MaxBy(e => cellsOf(e.Vnum))];
    }

    /// <summary>The most yang one opening can give</summary>
    public long BiggestYang() => Rule == BoxRule.Pct
        ? Entries.Where(e => e.Kind == BoxKind.Yang).Sum(e => (long)e.Count)
        : Entries.Where(e => e.Kind == BoxKind.Yang).Select(e => (long)e.Count).DefaultIfEmpty(0).Max();
}

/// <summary>
/// The boxes the operator's data has (<c>special_item_group.txt</c>, read like the other drop files): a group per box item, with
/// its <c>Type</c> and the lines <c>index item count chance</c>. The item is a number, <c>1</c> for yang or the word <c>exp</c>.
/// A line that cannot work is left out with a warning; a group with no good line is left out.
/// </summary>
internal sealed class SpecialItemGroups(ILogger<SpecialItemGroups> logger, IFileProvider files, IParserService parser, IItemManager items)
    : ILoadable
{
    private static readonly Encoding FileEncoding = CodePagesEncodingProvider.Instance.GetEncoding("EUC-KR")!;
    internal const string FileName = "special_item_group.txt";
    private Dictionary<uint, BoxGroup> _boxes = [];

    public BoxGroup? Get(uint boxVnum) => _boxes.GetValueOrDefault(boxVnum);

    public int Count => _boxes.Count;

    /// <summary>Every item a chest can give</summary>
    internal IEnumerable<uint> NamedItems => _boxes.Values.SelectMany(b => b.Entries).Where(e => e.Kind == BoxKind.Item).Select(e => e.Vnum);

    /// <summary>For tests and tools: the groups already parsed</summary>
    internal void Set(IEnumerable<BoxGroup> groups) => _boxes = groups.ToDictionary(g => g.BoxVnum);

    public async Task LoadAsync(CancellationToken token = default)
    {
        await items.LoadAsync(token);
        var file = files.GetFileInfo(FileName);
        if (!file.Exists) return;
        await using var fs = file.CreateReadStream();
        using var sr = new StreamReader(fs, FileEncoding);
        var loaded = new Dictionary<uint, BoxGroup>();
        foreach (var group in await parser.ParseFileGroupsAsync(sr, token))
        {
            if (Parse(group) is not { } box) continue;
            if (!loaded.TryAdd(box.BoxVnum, box)) logger.LogWarning("The box {Box} is in {File} twice: the first group stays", box.BoxVnum, FileName);
        }

        _boxes = loaded;
        logger.LogDebug("Found {Count:D} boxes", loaded.Count);
    }

    internal BoxGroup? Parse(ParserService.DataFileGroup group)
    {
        ArgumentNullException.ThrowIfNull(group);
        if (!uint.TryParse(group.Fields.GetValueOrDefault("Vnum"), CultureInfo.InvariantCulture, out var vnum) || items.GetItem(vnum) is null)
        {
            logger.LogWarning("The box group {Group} has no existing Vnum: left out", group.Name);
            return null;
        }

        var rule = group.Fields.GetValueOrDefault("Type")?.ToUpperInvariant() switch
        {
            "SPECIAL" => (BoxRule?)BoxRule.Special,
            "PCT" => BoxRule.Pct,
            _ => null,
        };
        if (rule is null)
        {
            logger.LogWarning("The box {Box} has a Type that is not special or pct: left out", vnum);
            return null;
        }

        var entries = new List<BoxEntry>();
        foreach (var row in group.Data)
        {
            var entry = ParseRow(vnum, rule.Value, row);
            if (entry is not null) entries.Add(entry.Value);
        }

        if (entries.Count == 0)
        {
            logger.LogWarning("The box {Box} has no usable line: left out", vnum);
            return null;
        }

        return new BoxGroup(vnum, rule.Value, [.. entries]);
    }

    /// <summary>A whole number or a decimal with a point and up to four decimals, read as digits: nothing drifts like a float</summary>
    private bool TryParseChance(uint box, string text, out long chance)
    {
        chance = 0;
        if (text.Contains(',', StringComparison.Ordinal))
        {
            logger.LogWarning("Box {Box}: the chance '{Chance}' has a comma: write decimals with a point (1.67): line left out", box, text);
            return false;
        }

        var dot = text.IndexOf('.', StringComparison.Ordinal);
        var whole = dot < 0 ? text : text[..dot];
        var fraction = dot < 0 ? "" : text[(dot + 1)..];
        if (whole.Length is 0 or > 10 || !whole.All(char.IsAsciiDigit) || !fraction.All(char.IsAsciiDigit) ||
            (dot >= 0 && fraction.Length is 0 or > 4))
        {
            return false;
        }

        chance = long.Parse(whole, CultureInfo.InvariantCulture) * BoxEntry.Scale;
        if (fraction.Length > 0) chance += long.Parse(fraction.PadRight(4, '0'), CultureInfo.InvariantCulture);
        return chance > 0;
    }

    private BoxEntry? ParseRow(uint box, BoxRule rule, List<string> row)
    {
        if (row.Count < 4 || !uint.TryParse(row[2], CultureInfo.InvariantCulture, out var count) || count == 0 ||
            !TryParseChance(box, row[3], out var chance))
        {
            logger.LogWarning("Box {Box}: the line {Line} is not 'index item count chance': left out", box, string.Join(' ', row));
            return null;
        }

        if (chance > (rule == BoxRule.Pct ? 100L : 1_000_000L) * BoxEntry.Scale)
        {
            logger.LogWarning("Box {Box}: the chance {Chance} is out of range ({Range}): line left out", box, row[3],
                rule == BoxRule.Pct ? "1 to 100" : "1 to 1,000,000");
            return null;
        }

        if (row[1].Equals("exp", StringComparison.OrdinalIgnoreCase))
        {
            return new BoxEntry(BoxKind.Experience, 0, Math.Min(count, int.MaxValue), chance);
        }

        if (!uint.TryParse(row[1], CultureInfo.InvariantCulture, out var vnum))
        {
            logger.LogWarning("Box {Box}: '{Item}' is not an item number or exp: line left out", box, row[1]);
            return null;
        }

        if (vnum == 1) return new BoxEntry(BoxKind.Yang, 0, YangLimit.CutAmount(count), chance);
        var proto = items.GetItem(vnum);
        if (proto is null)
        {
            logger.LogWarning("Box {Box}: the item {Item} does not exist: line left out", box, vnum);
            return null;
        }

        var stacks = (proto.Flags & Inventory.StackableFlag) != 0;
        if (count > (stacks ? Inventory.MaxStack : 1))
        {
            logger.LogWarning("Box {Box}: {Count} of the item {Item} is more than one stack ({Max}): line left out", box, count, vnum,
                stacks ? Inventory.MaxStack : 1);
            return null;
        }

        return new BoxEntry(BoxKind.Item, vnum, count, chance);
    }
}
