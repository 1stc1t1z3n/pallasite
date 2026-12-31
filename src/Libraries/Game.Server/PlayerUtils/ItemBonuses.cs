using Pallasite.Game.Extensions;
using Microsoft.Extensions.Options;
using System.Globalization;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Items;
using Pallasite.Game.Commands;

namespace Pallasite.Game.PlayerUtils;

/// <summary>
/// One row of <c>item_attr</c> or <c>item_attr_rare</c>: how likely the bonus is, its value per level (1-5) and
/// the highest level per kind of item (<see cref="ItemBonuses.AttributeSet"/>; 0: never on that kind)
/// </summary>
internal sealed record ItemAttributeRow(byte Apply, int Probability, int[] Values, byte[] MaxLevelBySet);

/// <summary>
/// The random bonus tables, read from <c>item_attr.txt</c> and <c>item_attr_rare.txt</c> in the data folder.
/// One row per line, by whitespace: <c>apply prob lv1 lv2 lv3 lv4 lv5 weapon body
/// wrist foots neck head shield ear</c>, the apply by number (<c>apply+0</c> in the classic table) or by its
/// <see cref="EApplyType"/> name; <c>#</c> starts a comment and a first line starting with <c>apply</c> is a header.
/// A missing file leaves its table empty: no bonus can be added.
/// </summary>
internal sealed class ItemAttributeTables(ILogger<ItemAttributeTables> logger, IFileProvider files, IOptions<GameOptions>? options = null)
    : ILoadable
{
    public IReadOnlyList<ItemAttributeRow> Normal { get; internal set; } = [];
    public IReadOnlyList<ItemAttributeRow> Rare { get; internal set; } = [];

    public async Task LoadAsync(CancellationToken token = default)
    {
        Normal = await ReadAsync("item_attr.txt", token);
        Rare = await ReadAsync("item_attr_rare.txt", token);
    }

    private async Task<IReadOnlyList<ItemAttributeRow>> ReadAsync(string name, CancellationToken token)
    {
        var file = files.GetFileInfo(name);
        if (!file.Exists)
        {
            logger.LogWarning("{Path} does not exist, no random bonuses from it", file.PhysicalPath ?? name);
            return [];
        }

        await using var stream = file.CreateReadStream();
        using var reader = new StreamReader(stream);
        return Parse(await reader.ReadToEndAsync(token), (line, text) =>
            logger.LogWarning("{File} line {Line} skipped, not a bonus row: {Text}", name, line, text), options?.Value.Lycan.Enabled ?? false);
    }

    /// <summary>
    /// The rows of one table, by apply as the original (<c>ORDER BY apply</c>); bad lines are skipped, values must fit
    /// a bonus (16 bits), and of an apply given twice the last line counts (the original keeps one row per apply)
    /// </summary>
    internal static List<ItemAttributeRow> Parse(string text, Action<int, string>? skipped = null, bool lycan = false)
    {
        var rows = new List<ItemAttributeRow>();
        var lines = text.Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i].Split('#')[0].Trim();
            if (line.Length == 0 || (i == 0 && line.StartsWith("apply", StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            var cells = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (cells.Length != 15 || !Enum.TryParse<EApplyType>(cells[0], true, out var apply) ||
                apply == EApplyType.NONE || !ApplyTypes.OfTheTables((byte)apply, lycan) || !int.TryParse(cells[1], out var probability) || probability < 0 ||
                !TryParseAll(cells[2..7], out short[] values) || !TryParseAll(cells[7..], out byte[] levels) ||
                levels.Any(x => x > ItemBonuses.MAX_LEVEL))
            {
                skipped?.Invoke(i + 1, lines[i].Trim());
                continue;
            }

            rows.RemoveAll(x => x.Apply == (byte)apply);
            rows.Add(new ItemAttributeRow((byte)apply, probability, [.. values.Select(x => (int)x)], levels));
        }

        return [.. rows.OrderBy(x => x.Apply)];
    }

    private static bool TryParseAll<T>(string[] cells, out T[] values) where T : IParsable<T>
    {
        values = new T[cells.Length];
        for (var i = 0; i < cells.Length; i++)
        {
            if (!T.TryParse(cells[i], null, out values[i]!))
            {
                return false;
            }
        }

        return true;
    }
}

/// <summary>
/// The bonuses a new item may come with (docs/design/items/item-bonuses.md): for what is found or given (drops, chests,
/// quest rewards, the staff's item command), never for what an NPC sells or a refine makes. One source of chance,
/// the DI's <see cref="Random"/>.
/// </summary>
internal sealed class CreationBonuses
{
    private readonly ItemAttributeTables _tables;
    private readonly Func<int, int, int> _roll;

    public CreationBonuses(ItemAttributeTables tables, Random random)
    {
        _tables = tables;
#pragma warning disable CA5394 // the DI's Random: SecureRandom (crypto) in production, a seeded one in tests
        _roll = (min, max) => random.Next(min, max + 1);
#pragma warning restore CA5394
    }

    /// <summary>What a given item came with, kind and value, for its line in the log of staff commands; nothing without bonuses</summary>
    public static string ForTheLog(ItemInstance item)
    {
        if (item.Attributes[0].Type == 0) return "";
        var list = item.Attributes.Where(a => a.Type != 0).Select(a => string.Create(CultureInfo.InvariantCulture, $"{(EApplyType)a.Type} {a.Value}"));
        return $" with {GmCommandChange.Listed([.. list])}";
    }

    /// <param name="chance">in percent, when something else than the item's own magic percentage says it (a kill group)</param>
    public void Draw(ItemData proto, ItemInstance item, int? chance = null) =>
        ItemBonuses.AtCreation(_tables.Normal, proto, item.Attributes, chance ?? proto.MagicItemPercentage, _roll);
}

/// <summary>
/// Random bonuses as the original: up to 5 normal bonuses (slots 0-4) drawn from
/// <c>item_attr</c> by probability, never one the item already has (its proto included), and up to 2 rare ones
/// (slots 5-6) drawn evenly from <c>item_attr_rare</c> at level 5 (or the kind's highest). <c>roll(min, max)</c> is
/// inclusive, as the original's random numbers. Works on a copy of the bonuses the caller then saves.
/// </summary>
internal static class ItemBonuses
{
    public const int NORMAL = 5, RARE = 2, MAX_LEVEL = 5;

    /// <summary>The chance (%) an add bonus item works, by the bonuses already there, as in the classic game (no public source)</summary>
    public static readonly int[] AddPercent = [100, 80, 60, 50, 30];

    /// <summary>The chance (%) of each level, 1 to 5, of an added bonus</summary>
    public static readonly int[] AddLevels = [40, 50, 10, 0, 0];

    /// <summary>The chance (%) of each level of a changed bonus</summary>
    public static readonly int[] ChangeLevels = [0, 10, 40, 35, 15];

    /// <summary>The same for the change item 76014</summary>
    public static readonly int[] ChangeLevels76014 = [0, 10, 50, 39, 1];

    /// <summary>The chance (%) of each level of the first bonus a new item comes with (no public source)</summary>
    public static readonly int[] CreationFirstLevels = [30, 40, 20, 8, 2];

    /// <summary>The same for its second and third (no public source)</summary>
    public static readonly int[] CreationOtherLevels = [50, 40, 10, 0, 0];

    // EArmorSubTypes: BODY, HEAD, SHIELD, WRIST, FOOTS, NECK, EAR -> ATTRIBUTE_SET_*: WEAPON, BODY, WRIST, FOOTS, NECK,
    // HEAD, SHIELD, EAR
    private static readonly int[] ArmourSets = [1, 5, 6, 2, 3, 4, 7];
    private const byte WEAPON_ARROW = 6, COSTUME_BODY = 0, COSTUME_HAIR = 1, COSTUME_WEAPON = 3;

    private const byte HitDamage = (byte)EApplyType.NORMAL_HIT_DAMAGE_BONUS, SkillDamage = (byte)EApplyType.SKILL_DAMAGE_BONUS;

    /// <summary>
    /// The weapons that are made with an average and a skill damage: families of ten (+0 to +9), by their first number
    /// divided by ten (180, 190, 290, 1130, 1170, 2150, 2170, 3160, 3210, 5110, 5120, 7160)
    /// </summary>
    public static bool HasDamagePair(uint vnum) => vnum / 10 is 18 or 19 or 29 or 113 or 117 or 215 or 217 or 316 or 321 or 511 or 512 or 716;

    /// <summary>
    /// The average and the skill damage of such a weapon, in the first free places, the average first; a 0 is not written.
    /// The skill damage is a normal draw (middle 0, deviation 5) plus 0.5, cut towards zero and held within -30..30; the
    /// average is twice its opposite plus an extra. The numbers have no public source.
    /// </summary>
    public static void DamagePair(ItemAttribute[] bonuses, Func<int, int, int> roll)
    {
        const int Steps = 1_000_000;
        var normal = 5 * Math.Sqrt(-2 * Math.Log(roll(1, Steps) / (double)Steps)) * Math.Cos(2 * Math.PI * roll(1, Steps) / Steps);
        var skill = Math.Clamp((int)(normal + 0.5), -30, 30);
        var extra = Math.Abs(skill) <= 20 ? Math.Abs(roll(-8, 8) + roll(-8, 8)) + roll(1, 4) : roll(1, 5);
        var average = extra - 2 * skill;
        var slot = Count(bonuses);
        if (average != 0) bonuses[slot++] = new ItemAttribute(HitDamage, (short)average);
        if (skill != 0) bonuses[slot] = new ItemAttribute(SkillDamage, (short)skill);
    }

    /// <summary>
    /// A new item of this number for the places that write one without the proto at hand (a new character's kit, /full_set, a
    /// quest's drop): a weapon of <see cref="HasDamagePair"/> is made by the item manager, so it is never without its pair
    /// </summary>
    public static ItemInstance New(IItemManager items, uint vnum, byte count = 1) =>
        HasDamagePair(vnum) && items.GetItem(vnum) is { } proto ? items.CreateItem(proto, count) : new ItemInstance { ItemId = vnum, Count = count };

    /// <summary>The kind of item for the tables; -1: no random bonuses</summary>
    public static int AttributeSet(ItemData proto) => (EItemType)proto.Type switch
    {
        EItemType.WEAPON => proto.Subtype == WEAPON_ARROW ? -1 : 0,
        EItemType.ARMOR => proto.Subtype < ArmourSets.Length ? ArmourSets[proto.Subtype] : -1,
        EItemType.COSTUME => proto.Subtype switch { COSTUME_BODY => 1, COSTUME_HAIR => 5, COSTUME_WEAPON => 0, _ => -1 },
        _ => -1,
    };

    /// <summary>Normal bonuses until the first empty slot</summary>
    public static int Count(ItemAttribute[] bonuses)
    {
        var i = 0;
        while (i < NORMAL && bonuses[i].Type != 0) i++;
        return i;
    }

    public static int RareCount(ItemAttribute[] bonuses) =>
        (bonuses[NORMAL].Type != 0 ? 1 : 0) + (bonuses[NORMAL + 1].Type != 0 ? 1 : 0);

    /// <summary>
    /// One more normal bonus: the level by <see cref="AddLevels"/>, the bonus by
    /// <c>item_attr</c>. Nothing when the item has 5.
    /// </summary>
    public static void Add(IReadOnlyList<ItemAttributeRow> table, ItemData proto, ItemAttribute[] bonuses,
        Func<int, int, int> roll)
    {
        if (Count(bonuses) < NORMAL)
        {
            Put(table, proto, bonuses, AddLevels, roll);
        }
    }

    /// <summary>
    /// New normal bonuses, as many as there were: all cleared, then each drawn again with
    /// <paramref name="levels"/>. A weapon of <see cref="HasDamagePair"/> draws its pair anew first and is filled up to
    /// the number it had. Nothing when there were none.
    /// </summary>
    public static void Change(IReadOnlyList<ItemAttributeRow> table, ItemData proto, ItemAttribute[] bonuses,
        int[] levels, Func<int, int, int> roll)
    {
        var count = Count(bonuses);
        Array.Fill(bonuses, default, 0, NORMAL);
        if (count > 0 && HasDamagePair(proto.Id)) DamagePair(bonuses, roll);
        for (var i = Count(bonuses); i < count; i++)
        {
            Put(table, proto, bonuses, levels, roll);
        }
    }

    /// <summary>
    /// The bonuses of a new item: with <paramref name="chance"/> percent one bonus, then a second and a third, each
    /// tried on its own (a weapon 20 and 5 %, a body armour 10 and 2 %, the rest 10 and 1 %). Drawn like an added
    /// bonus, never a rare one; nothing for what takes no bonus or without the table. The numbers have no public source.
    /// </summary>
    public static void AtCreation(IReadOnlyList<ItemAttributeRow> table, ItemData proto, ItemAttribute[] bonuses,
        int chance, Func<int, int, int> roll)
    {
        if (chance <= 0 || table.Count == 0 || AttributeSet(proto) < 0 || roll(1, 100) > chance)
        {
            return;
        }

        var (second, third) = (EItemType)proto.Type == EItemType.WEAPON ? (20, 5)
            : (EItemType)proto.Type == EItemType.ARMOR && proto.Subtype == 0 ? (10, 2)
            : (10, 1);
        Put(table, proto, bonuses, CreationFirstLevels, roll);
        if (roll(1, 100) <= second) Put(table, proto, bonuses, CreationOtherLevels, roll);
        if (roll(1, 100) <= third) Put(table, proto, bonuses, CreationOtherLevels, roll);
    }

    /// <summary>One more rare bonus; false when there are 2 or none can go in</summary>
    public static bool AddRare(IReadOnlyList<ItemAttributeRow> table, ItemData proto, ItemAttribute[] bonuses,
        Func<int, int, int> roll)
    {
        var count = RareCount(bonuses);
        var set = AttributeSet(proto);
        if (count >= RARE || set < 0)
        {
            return false;
        }

        var available = table.Where(r => r.MaxLevelBySet[set] > 0 &&
                                         !bonuses[NORMAL..].Any(b => b.Type == r.Apply)).ToArray();
        if (available.Length == 0)
        {
            return false; // the original indexes an empty list here
        }

        var row = available[roll(0, available.Length - 1)];
        var level = Math.Min(MAX_LEVEL, (int)row.MaxLevelBySet[set]);
        bonuses[NORMAL + count] = new ItemAttribute(row.Apply, (short)row.Values[level - 1]);
        return true;
    }

    /// <summary>
    /// The rare bonuses drawn again, as many as there were; false if none, or if no rare
    /// row fits the kind of item (the original would clear them first and then index an empty list)
    /// </summary>
    public static bool ChangeRare(IReadOnlyList<ItemAttributeRow> table, ItemData proto, ItemAttribute[] bonuses,
        Func<int, int, int> roll)
    {
        var count = RareCount(bonuses);
        var set = AttributeSet(proto);
        if (count == 0 || set < 0 || !table.Any(r => r.MaxLevelBySet[set] > 0))
        {
            return false;
        }

        Array.Fill(bonuses, default, NORMAL, count);
        for (var i = 0; i < count; i++)
        {
            AddRare(table, proto, bonuses, roll);
        }

        return true;
    }

    // Putting a bonus: the level by the table (a table short of 100 % can give level 6, which puts nothing),
    // then the bonus of that level
    private static void Put(IReadOnlyList<ItemAttributeRow> table, ItemData proto, ItemAttribute[] bonuses,
        int[] levels, Func<int, int, int> roll)
    {
        var percent = roll(1, 100);
        var level = 0;
        while (level < MAX_LEVEL && percent > levels[level])
        {
            percent -= levels[level++];
        }

        level++;
        var set = AttributeSet(proto);
        if (set < 0 || level > MAX_LEVEL)
        {
            return;
        }

        // the two damage bonuses come to a weapon only as its pair, when it is made or changed
        var available = table.Where(r => r.MaxLevelBySet[set] > 0 && !(set == 0 && r.Apply is HitDamage or SkillDamage) &&
                                         !Has(proto, bonuses, r.Apply)).ToArray();
        var total = available.Sum(r => r.Probability);
        if (total <= 0)
        {
            return;
        }

        var draw = roll(1, total);
        var row = available.First(r => (draw -= r.Probability) <= 0);
        level = Math.Min(level, row.MaxLevelBySet[set]);
        var value = row.Values[Math.Min(MAX_LEVEL, level) - 1];
        if (value != 0)
        {
            bonuses[Count(bonuses)] = new ItemAttribute(row.Apply, (short)value);
        }
    }

    // Whether the item has a bonus: the proto's applies and the normal bonuses (not the rare ones)
    private static bool Has(ItemData proto, ItemAttribute[] bonuses, byte apply)
    {
        foreach (var a in proto.Applies)
            if (a.Type == apply) return true;
        foreach (var b in bonuses.AsSpan(0, NORMAL)) // a span: this runs for every row of the table on a kill
            if (b.Type == apply) return true;
        return false;
    }
}
