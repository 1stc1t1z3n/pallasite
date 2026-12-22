using System.Globalization;
using Microsoft.Extensions.Logging.Abstractions;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Game.Types.Monsters;
using Pallasite.API.Game.Types.Skills;
using Pallasite.API.Game.World;
using Pallasite.Core.Constants;
using Pallasite.Game.Extensions;
using Pallasite.Game.PlayerUtils;
using Pallasite.Game.Services;
using Pallasite.Game.Skills;
using Pallasite.Game.World;
using Pallasite.Game.World.Entities;

namespace Pallasite.WikiExportTool;

/// <summary>A map players can be in: its number and its size in squares of 256 cells. The folder it is read from never goes out.</summary>
internal sealed record WikiMap(uint Id, uint Width, uint Height, SpawnPoint[] Spawns);

/// <summary>What the server's own loaders read, before anything is left out</summary>
internal sealed record WikiSource(
    IItemManager ItemManager, IReadOnlyList<ItemData> Items, IReadOnlyList<MonsterData> Monsters, IReadOnlyList<SkillData> Skills,
    IDropProvider Drops, RefineTables Refine, ItemAttributeTables Bonuses, INpcShopProvider Shops, IExperienceManager Experience,
    IReadOnlyList<WikiMap> Maps, IReadOnlyDictionary<uint, SpawnGroup> Groups, IReadOnlyDictionary<uint, SpawnGroupCollection> Choices,
    GameOptions Options);

/// <summary>
/// The data of a server as players may read it (docs/docs/Guides/wiki-export.md): one list of rows per file, in the order of their numbers, so
/// that the same data gives the same bytes. Chances and prices are worked out with the server's own code.
/// </summary>
internal static class WikiExport
{
    public const int Format = 1;

    /// <summary>The only file that is not always there</summary>
    public const string SpotsFile = "spots";

    private const int CellsPerSquare = 256, UnitsPerCell = 100; // Map.MAP_UNIT is 25600 units, and a cell of the spawn files is 100

    private static readonly string[] Areas = ["northwest", "north", "northeast", "west", "centre", "east", "southwest", "south", "southeast"];

    private static readonly string[] Resistances =
        ["sword", "twoHanded", "dagger", "bell", "fan", "bow", "fire", "lightning", "magic", "wind", "poison"]; // MonsterData.Resists

    // ItemBonuses.AttributeSet
    private static readonly string[] BonusPieces = ["weapon", "body", "wrist", "foots", "neck", "head", "shield", "ear"];

    /// <param name="source">What the loaders read</param>
    /// <param name="includeUnobtainable">Also what no player can get or learn by the data: for a realm being prepared, never to publish</param>
    /// <param name="includeSpots">Also the rectangles where monsters appear, for a wiki that draws them on a map</param>
    /// <returns>The files, and how many items and skills were left out</returns>
    public static (IReadOnlyList<(string File, IReadOnlyList<object> Rows)> Files, int LeftOutItems, int LeftOutSkills) Build(
        WikiSource source, bool includeUnobtainable = false, bool includeSpots = false)
    {
        ArgumentNullException.ThrowIfNull(source);
        var places = source.Maps.SelectMany(m => Places(source, m)).OrderBy(p => p.Map).ThenBy(p => p.Monster).ToList();

        // Only what can be met: a monster that no map has is content still to come, or a leftover. Doors, portals and area marks are no monsters.
        var met = places.Select(p => p.Monster).ToHashSet();
        var monsters = source.Monsters.Where(m => met.Contains(m.Id) && m.Type is (EEntityType.MONSTER or EEntityType.NPC or EEntityType.STONE)).DistinctBy(m => m.Id).OrderBy(m => m.Id).ToList();
        var known = monsters.Select(m => m.Id).ToHashSet();
        places.RemoveAll(p => !known.Contains(p.Monster));

        var drops = monsters.SelectMany(m => Drops(source, m)).Concat(CommonDrops(source)).Where(d => source.ItemManager.GetItem(d.Item) is not null).ToList();
        var shops = Shops(source, known);
        var obtainable = Obtainable(source, drops, shops);
        var books = source.Items.Where(i => i.Type == (byte)EItemType.SKILLBOOK && obtainable.Contains(i.Id)).Select(i => i.Values[0]).ToHashSet();
        var learnable = source.Skills.Where(s => PlayerSkills.CanBeLearned(s, books.Contains((int)s.Id))).Select(s => s.Id).ToHashSet();

        // The same rule for the items and the skills: what nobody can get is content still to come, or a leftover.
        bool GoesOut(uint item) => includeUnobtainable || obtainable.Contains(item);
        var items = source.Items.Where(i => GoesOut(i.Id)).OrderBy(i => i.Id).ToList();
        var skills = source.Skills.Where(s => includeUnobtainable || learnable.Contains(s.Id)).OrderBy(s => s.Id).ToList();
        var sets = items.Where(i => i.UpgradeId != 0 && GoesOut(i.UpgradeId)).Select(i => (uint)i.UpgradeSet).ToHashSet();
        IReadOnlyList<(string, IReadOnlyList<object>)> files =
        [
            ("items", [.. items.Select(i => Item(i, obtainable.Contains(i.Id), GoesOut(i.UpgradeId)))]),
            ("monsters", [.. monsters.Select(m => Monster(m, source.Options.Rates.GoldAmount))]),
            ("skills", [.. skills.Select(s => Skill(s, learnable.Contains(s.Id)))]),
            ("maps", [.. source.Maps.OrderBy(m => m.Id).Select(m => new { m.Id, m.Width, m.Height })]),
            ("places", places),
            ("drops", drops),
            ("shops", [.. shops]),
            ("upgrades", [.. source.Refine.Rows.Where(r => includeUnobtainable || sets.Contains(r.Key)).OrderBy(r => r.Key).Select(r => new
            {
                Set = r.Key, Yang = r.Value.Cost, Chance = r.Value.Probability, Materials = r.Value.Materials.Select(m => new { Item = m.Vnum, m.Count })
            })]),
            ("scrolls", [.. source.Refine.Scrolls.Where(s => GoesOut(s.Key)).OrderBy(s => s.Key).Select(s => new
            {
                Item = s.Key, s.Value.Kind, s.Value.Chances, s.Value.MinLevel, s.Value.MaxLevel,
                OnFailure = Refine.Decide(s.Value.Kind, success: false, hasLowerLevel: true)
            })]),
            ("bonuses", [.. Bonuses(source.Bonuses.Normal, rare: false), .. Bonuses(source.Bonuses.Rare, rare: true)]),
            ("rules", [Rules(source)]),
            .. includeSpots ? [(SpotsFile, [.. source.Maps.OrderBy(m => m.Id).SelectMany(m => Spots(source, m, known))])] : Array.Empty<(string, IReadOnlyList<object>)>()
        ];
        return (files, source.Items.Count - items.Count, source.Skills.Count - skills.Count);
    }

    /// <param name="item">The item</param>
    /// <param name="obtainable">The flag of the row</param>
    /// <param name="hasNext">What it is upgraded to goes out too; else the row says there is no upgrade, and not which one there will be</param>
    private static object Item(ItemData item, bool obtainable, bool hasNext) => new
    {
        item.Id, Name = item.TranslatedName, item.Type, item.Subtype, item.Size,
        Restrictions = Words((EAntiFlags)item.AntiFlags), WearSlots = Words((EWearFlags)item.WearFlags),
        Limits = item.Limits.Where(l => l.Type != 0).Select(l => new { Type = (ELimitType)l.Type, l.Value }),
        Bonuses = item.Applies.Where(a => a.Type != 0).Select(a => new { Type = (EApplyType)a.Type, Value = (int)a.Value }),
        item.Values, item.BuyPrice, item.SellPrice, UnitsPerYang = Shop.IsUnitsPerGold(item),
        UpgradesTo = hasNext ? item.UpgradeId : 0, UpgradeSet = hasNext ? item.UpgradeSet : 0, Obtainable = obtainable
    };

    private static object Monster(MonsterData monster, int yangRate) => new
    {
        monster.Id, Name = monster.TranslatedName, Kind = monster.Type, Rank = (EMonsterLevel)monster.Rank, monster.Level, Health = monster.Hp,
        Damage = new { Min = monster.DamageRange.ElementAtOrDefault(0), Max = monster.DamageRange.ElementAtOrDefault(1) },
        Defence = monster.Defence, monster.Experience, Yang = new { Min = RatesOptions.Scale(monster.MinGold, yangRate), Max = RatesOptions.Scale(monster.MaxGold, yangRate) },
        Recovery = new { Seconds = monster.RegenDelay, Percent = monster.RegenPercentage }, Fights = monster.BattleType,
        Races = Words((ERaceFlags)monster.RaceFlag), Behaviour = Words(monster.AiFlag),
        // only what the server does something with
        Immunities = new[] { (Entity.ImmuneStun, "STUN"), (Entity.ImmuneSlow, "SLOW") }.Where(i => (monster.ImmuneFlag & i.Item1) != 0).Select(i => i.Item2),
        // a weakness is a negative number in a byte
        Resistances = Resistances.Zip(monster.Resists, (name, value) => (name, value)).Where(r => r.value != 0).ToDictionary(r => r.name, r => (int)(sbyte)r.value)
    };

    private static object Skill(SkillData skill, bool obtainable) => new
    {
        Id = (uint)skill.Id, skill.Name, Category = skill.Type, skill.MaxLevel, skill.LevelLimit, skill.PointOn, Effect = skill.PointPoly,
        skill.PointOn2, Effect2 = skill.PointPoly2, Cost = skill.SpCostPoly, Duration = skill.DurationPoly, Cooldown = skill.CooldownPoly,
        Flags = Words(skill.Flags), MaxHits = skill.MaxHit, Range = skill.TargetRange, skill.SplashRange,
        RequiredSkill = skill.PrerequisiteSkillVnum, RequiredLevel = skill.PrerequisiteSkillLevel, Obtainable = obtainable
    };

    internal sealed record Place(uint Map, uint Monster, double Count, int RespawnMin, int RespawnMax, IReadOnlyList<string> Areas);

    /// <summary>
    /// Every spawn point of the map added up by monster: how many at the same time, how long until they come back and in which of nine parts of
    /// the map, the three fullest ones. The points themselves stay in the server: with them, a bot needs no eyes. For a monster with a single
    /// point, a boss, not even the part goes out.
    /// </summary>
    private static IEnumerable<Place> Places(WikiSource source, WikiMap map)
    {
        var found = new Dictionary<uint, (double[] Areas, int Points, int Min, int Max)>();
        var people = source.Monsters.Where(m => m.Type == EEntityType.NPC).Select(m => m.Id).ToHashSet();
        foreach (var spawn in map.Spawns)
        {
            var column = (int)Math.Clamp(spawn.X * 3L / Math.Max(1, map.Width * CellsPerSquare), 0, 2);
            var row = (int)Math.Clamp(spawn.Y * 3L / Math.Max(1, map.Height * CellsPerSquare), 0, 2);
            foreach (var (monster, count) in Spawned(source, spawn))
            {
                var (areas, points, min, max) = found.GetValueOrDefault(monster, (new double[Areas.Length], 0, spawn.RespawnTime, spawn.RespawnTime));
                areas[row * 3 + column] += count;
                found[monster] = (areas, points + 1, Math.Min(min, spawn.RespawnTime), Math.Max(max, spawn.RespawnTime));
            }
        }

        return found.Select(f => new Place(map.Id, f.Key, Math.Round(f.Value.Areas.Sum(), 2), f.Value.Min, f.Value.Max,
            f.Value.Points == 1 && !people.Contains(f.Key) ? [] : [.. f.Value.Areas.Index().Where(a => a.Item > 0).OrderByDescending(a => a.Item).Take(3).Select(a => Areas[a.Index])]));
    }

    /// <summary>What a spawn point puts in the map, on average</summary>
    private static IEnumerable<(uint Monster, double Count)> Spawned(WikiSource source, SpawnPoint spawn)
    {
        // as Map.SpawnGroup: a collection gives one of its groups, all with the same chance; the other kinds spawn nothing
        uint[][] options = spawn.Type switch
        {
            ESpawnPointType.MONSTER => [[spawn.Monster]],
            ESpawnPointType.GROUP => [Members(source, spawn.Monster)],
            ESpawnPointType.GROUP_COLLECTION when source.Choices.TryGetValue(spawn.Monster, out var choice) => [.. choice.Groups.Select(g => Members(source, g.Id))],
            _ => []
        };
        return options.SelectMany(o => o).CountBy(m => m).Select(m => (m.Key, (double)m.Value / options.Length));
    }

    /// <summary>A rectangle of the map, in game units from its north-west corner, and what appears in it</summary>
    /// <param name="Respawn">Seconds</param>
    internal sealed record Spot(uint Map, int Left, int Top, int Width, int Height, int Respawn, IReadOnlyList<SpotMonster> Monsters);

    internal sealed record SpotMonster(uint Monster, double Count);

    /// <summary>
    /// The rectangles of the spawn files, one for each point, in the order of the files. As in <see cref="Places"/>, a monster with a single point is left out
    /// unless it is a person: where a boss waits is for the players to find.
    /// </summary>
    private static IEnumerable<Spot> Spots(WikiSource source, WikiMap map, HashSet<uint> known)
    {
        var people = source.Monsters.Where(m => m.Type == EEntityType.NPC).Select(m => m.Id).ToHashSet();
        var points = map.Spawns.SelectMany(s => Spawned(source, s)).CountBy(m => m.Monster).ToDictionary();
        var (right, bottom) = ((int)map.Width * CellsPerSquare, (int)map.Height * CellsPerSquare);
        foreach (var spawn in map.Spawns)
        {
            SpotMonster[] monsters = [.. Spawned(source, spawn).Where(m => known.Contains(m.Monster) && (points[m.Monster] > 1 || people.Contains(m.Monster)))
                .Select(m => new SpotMonster(m.Monster, Math.Round(m.Count, 2)))];
            if (monsters.Length == 0) continue;
            var (left, top) = (Math.Clamp(spawn.X - spawn.RangeX, 0, right), Math.Clamp(spawn.Y - spawn.RangeY, 0, bottom));
            yield return new(map.Id, left * UnitsPerCell, top * UnitsPerCell, (Math.Clamp(spawn.X + spawn.RangeX, left, right) - left) * UnitsPerCell,
                (Math.Clamp(spawn.Y + spawn.RangeY, top, bottom) - top) * UnitsPerCell, spawn.RespawnTime, monsters);
        }
    }

    private static uint[] Members(WikiSource source, uint group) =>
        source.Groups.TryGetValue(group, out var found) ? [found.Leader, .. found.Members.Select(m => m.Id)] : [];

    /// <param name="Monster">Null: any monster of <paramref name="Rank"/></param>
    /// <param name="Chance">In % for each kill, with the player at the level of the monster and without bonuses; the rate of the server is in it</param>
    /// <param name="Rule"><c>each</c> is drawn on its own, <c>oneOf</c> is one item of a list, <c>fromLevel</c> does not change with the levels</param>
    internal sealed record Drop(uint? Monster, EMonsterLevel? Rank, uint Item, uint Count, double Chance, string Rule, uint MinLevel = 0, uint MaxLevel = 0);

    private static IEnumerable<Drop> Drops(WikiSource source, MonsterData monster)
    {
        var delta = Delta(source);
        foreach (var drop in source.Drops.GetDropItemsGroupForMob(monster.Id)?.Drops ?? [])
            yield return new(monster.Id, null, drop.ItemProtoId, Amount(source, drop.ItemProtoId, drop.Amount),
                Percent(DropProvider.TableChance(drop.Chance, TableDelta(source, drop.ItemProtoId))), "each");
        foreach (var drop in source.Drops.EtcDrops.Where(d => d.ItemProtoId == monster.DropItemId))
            yield return new(monster.Id, null, drop.ItemProtoId, Amount(source, drop.ItemProtoId, 1),
                Percent(DropProvider.TableChance(drop.Multiplier, TableDelta(source, drop.ItemProtoId))), "each");
        if (source.Drops.GetMonsterDropsForMob(monster.Id) is { IsEmpty: false } group)
        {
            for (var i = 0; i < group.Drops.Length; i++)
            {
                yield return new(monster.Id, null, group.Drops[i].ItemProtoId, Amount(source, group.Drops[i].ItemProtoId, group.Drops[i].Amount),
                    Round(Percent(DropProvider.KillGroupChance(group.MinKillCount, delta)) * group.ShareOf(i)), "oneOf");
            }
        }

        foreach (var group2 in source.Drops.LevelDrops.Where(d => d.MonsterProtoId == monster.Id))
        foreach (var drop in group2.Drops)
            yield return new(monster.Id, null, drop.ItemProtoId, Amount(source, drop.ItemProtoId, drop.Amount), Percent(drop.Chance, DropProvider.LevelDropRange), "fromLevel", group2.LevelLimit);

        // the spirit stones of a metin: one of the list, and then its grade
        var options = source.Options.Drops;
        if (monster.Type != EEntityType.STONE || options.MetinStones.FirstOrDefault(s => s.MonsterProtoId == monster.Id) is not { } metin) yield break;
        var grades = Enumerable.Range(0, DropProvider.StoneGradeRolls).GroupBy(roll => DropProvider.StoneGrade(metin.RankChance, roll))
            .Select(g => (Grade: g.Key, Part: g.Count() / (double)DropProvider.StoneGradeRolls)).OrderBy(g => g.Grade).ToList();
        foreach (var stone in options.SpiritStones)
        foreach (var (grade, part) in grades)
            yield return new(monster.Id, null, stone + (uint)grade * DropProvider.StoneGradeStep, 1,
                Round(Percent(DropProvider.MetinChance(metin.DropChance, delta)) * part / options.SpiritStones.Count), "oneOf");
    }

    private static IEnumerable<Drop> CommonDrops(WikiSource source) => source.Drops.CommonDrops.Select(d =>
        new Drop(null, (EMonsterLevel)d.Rank, d.ItemProtoId, Amount(source, d.ItemProtoId, 1),
            Percent(DropProvider.TableChance(d.Chance, TableDelta(source, d.ItemProtoId))), "common", d.MinLevel, d.MaxLevel));

    /// <summary>For a player at the level of the monster (100 %) and without bonuses</summary>
    private static int Delta(WikiSource source) => DropProvider.Delta(100, source.Options.Rates.Item);

    /// <summary>The same without the rate of the items, for the yang of a table (item number 1): the server's own choice (<see cref="DropProvider.TableDelta"/>)</summary>
    private static int TableDelta(WikiSource source, uint item) =>
        DropProvider.TableDelta(item, Delta(source), DropProvider.Delta(100, 100));

    /// <summary>What a drop gives: the count of an item, and for yang (item number 1) the amount after the server's yang rate</summary>
    private static uint Amount(WikiSource source, uint item, uint count) => item == 1 ? source.Drops.TableYangAmount(count) : count;

    private static double Percent(double chance, int range = DropProvider.DropRange) => Round(Math.Min(100, chance / range * 100));

    // a chance is a float in the server: past this it is only noise
    private static double Round(double percent) => Math.Round(percent, 6);

    internal sealed record ShopRow(uint Npc, IReadOnlyList<ShopEntry> Items);

    internal sealed record ShopEntry(uint Item, uint Count, uint Price);

    /// <summary>Through the server's own shop, which sets the price and refuses what does not fit. One whose keeper is nowhere cannot be opened.</summary>
    private static List<ShopRow> Shops(WikiSource source, HashSet<uint> known)
    {
        var rows = new SortedDictionary<uint, ShopRow>(); // of two shops of the same NPC the server keeps the last
        foreach (var definition in source.Shops.Shops.Where(s => known.Contains(s.Monster)))
        {
            var shop = new Shop(source.ItemManager, NullLogger.Instance);
            foreach (var item in definition.Items) shop.AddItem(item.Item, item.Amount);
            if (shop.Items.Count > 0) rows[definition.Monster] = new(definition.Monster, [.. shop.Items.Select(i => new ShopEntry(i.ItemId, i.Count, i.Price))]);
        }

        return [.. rows.Values];
    }

    /// <summary>
    /// What drops, is sold or comes from upgrading one of those with materials that can be had too. A quest or a command can give others: the
    /// data does not say so.
    /// </summary>
    private static HashSet<uint> Obtainable(WikiSource source, List<Drop> drops, List<ShopRow> shops)
    {
        var found = drops.Select(d => d.Item).Concat(shops.SelectMany(s => s.Items).Select(i => i.Item)).ToHashSet();
        int before;
        do
        {
            before = found.Count;
            foreach (var item in source.Items.Where(i => i.UpgradeId != 0 && found.Contains(i.Id)))
                if (source.Refine.Rows.TryGetValue(item.UpgradeSet, out var upgrade) && upgrade.Materials.All(m => found.Contains(m.Vnum)) && source.ItemManager.GetItem(item.UpgradeId) is not null)
                    found.Add(item.UpgradeId);
        } while (found.Count > before);

        return found;
    }

    private static IEnumerable<object> Bonuses(IReadOnlyList<ItemAttributeRow> rows, bool rare) => rows.OrderBy(r => r.Apply).Select(r => new
    {
        Type = (EApplyType)r.Apply, Rare = rare, Weight = r.Probability, r.Values,
        MaxLevels = BonusPieces.Zip(r.MaxLevelBySet, (piece, level) => (piece, level)).Where(p => p.level > 0).ToDictionary(p => p.piece, p => (int)p.level)
    });

    private static object Rules(WikiSource source) => new
    {
        source.Experience.MaxLevel,
        Experience = Enumerable.Range(1, source.Experience.MaxLevel).Select(l => source.Experience.GetNeededExperience((byte)l)),
        Rates = source.Options.Rates.Exp.OrderBy(b => b.From).Select(b => new { b.From, Percent = b.Rate }),
        YangChanceRate = source.Options.Rates.GoldDrop,
        PartyBonus = Enumerable.Range(2, API.Game.Party.PartyData.MaxMembers - 1).Select(source.Options.Rates.PartyBonusFor),
        // from 15 levels under the player to 15 above, in %
        LevelGap = new { Experience = ExperienceConstants.Table, Drops = source.Options.Drops.Delta.NormalOrOriginal, BossDrops = source.Options.Drops.Delta.BossOrOriginal },
        SashCap = source.Options.Sash.MaxAbsorption,
        BonusAddChance = ItemBonuses.AddPercent, BonusAddLevels = ItemBonuses.AddLevels, BonusChangeLevels = ItemBonuses.ChangeLevels,
        Blacksmiths = source.Refine.Blacksmiths.Order()
    };

    /// <summary>The names of the flags; one the server has no name for is left out: it does nothing with it.</summary>
    private static IEnumerable<string> Words<T>(T flags) where T : struct, Enum =>
        Enum.GetValues<T>().Where(f => Convert.ToUInt64(f, CultureInfo.InvariantCulture) != 0 && flags.HasFlag(f)).Select(f => f.ToString()).Distinct();
}
