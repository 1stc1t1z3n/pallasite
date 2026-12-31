using System.Globalization;
using Microsoft.Extensions.Logging.Abstractions;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Game.Types.Monsters;
using Pallasite.API.Game.Types.Players;
using Pallasite.API.Game.Types.Skills;
using Pallasite.API.Game.World;
using Pallasite.Core.Constants;
using Pallasite.Game;
using Pallasite.Game.Alchemist;
using Pallasite.Game.Brewing;
using Pallasite.Game.Drops;
using Pallasite.Game.Fishing;
using Pallasite.Game.Lands;
using Pallasite.Game.Mining;
using Pallasite.Game.PacketHandlers.Game;
using Pallasite.Game.Dungeons;
using Pallasite.Game.Extensions;
using Pallasite.Game.PlayerUtils;
using Pallasite.Game.Quest.Files;
using Pallasite.Game.Services;
using Pallasite.Game.Skills;
using Pallasite.Game.World;
using Pallasite.Game.World.AI;
using Pallasite.Game.World.Entities;

namespace Pallasite.WikiExportTool;

/// <summary>A map players can be in: its number and its size in squares of 256 cells. The folder it is read from never goes out.</summary>
internal sealed record WikiMap(uint Id, uint Width, uint Height, SpawnPoint[] Spawns);

/// <summary>What the server's own loaders read, before anything is left out</summary>
internal sealed record WikiSource(
    IItemManager ItemManager, IReadOnlyList<ItemData> Items, IReadOnlyList<MonsterData> Monsters, IAnimationManager Animations, IReadOnlyList<SkillData> Skills,
    IDropProvider Drops, RefineTables Refine, ItemAttributeTables Bonuses, INpcShopProvider Shops, IExperienceManager Experience,
    IReadOnlyList<WikiMap> Maps, IReadOnlyDictionary<uint, SpawnGroup> Groups, IReadOnlyDictionary<uint, SpawnGroupCollection> Choices,
    GameOptions Options, IReadOnlyList<DungeonFile>? Dungeons = null, IReadOnlyList<QuestDefinition>? Quests = null,
    SpecialItemGroups? Chests = null, BrewingFile? Brewing = null, FishingFile? Fishing = null, MiningFile? Mining = null, AlchemistFile? Alchemist = null,
    BuildingFile? Buildings = null);

/// <summary>
/// The data of a server as players may read it (docs/guide/guides/wiki-export.md): one list of rows per file, in the order of their numbers, so
/// that the same data gives the same bytes. Chances and prices are worked out with the server's own code.
/// </summary>
internal static class WikiExport
{
    public const int Format = 1;

    /// <summary>The files that are not always there</summary>
    public const string SpotsFile = "spots", WardsFile = "wardsAndBoosts";

    /// <summary>How many cells the grid of the spots has on each side of a map. More of them would say the place of each monster.</summary>
    public const int SpotCells = 50;

    private const int CellsPerSquare = 256, UnitsPerCell = 100; // Map.MAP_UNIT is 25600 units, and a cell of the spawn files is 100

    private static readonly string[] Areas = ["northwest", "north", "northeast", "west", "centre", "east", "southwest", "south", "southeast"];

    private static readonly string[] Resistances =
        ["sword", "twoHanded", "dagger", "bell", "fan", "bow", "fire", "lightning", "magic", "wind", "poison"]; // MonsterData.Resists

    // ItemBonuses.AttributeSet
    private static readonly string[] BonusPieces = ["weapon", "body", "wrist", "foots", "neck", "head", "shield", "ear"];

    /// <param name="source">What the loaders read</param>
    /// <param name="includeUnobtainable">Also what no player can get or learn by the data: for a realm being prepared, never to publish</param>
    /// <param name="includeSpots">Also the parts of each map, to a fiftieth of its side, where monsters appear: for a wiki that draws them</param>
    /// <returns>The files, and how many items and skills were left out</returns>
    public static (IReadOnlyList<(string File, IReadOnlyList<object> Rows)> Files, int LeftOutItems, int LeftOutSkills) Build(
        WikiSource source, bool includeUnobtainable = false, bool includeSpots = false)
    {
        ArgumentNullException.ThrowIfNull(source);
        var places = source.Maps.SelectMany(m => Places(source, m)).OrderBy(p => p.Map).ThenBy(p => p.Monster).ToList();

        // Only what can be met: a monster that no map and no dungeon has is content still to come, or a leftover. Doors, portals and area marks are no monsters.
        var (dungeons, inDungeons, droppingThere) = Dungeons(source);
        // on an open map one that gets up as another leaves nothing: the last one it gets up as does, and is met there too
        var rising = source.Monsters.DistinctBy(m => m.Id).ToDictionary(m => m.Id, m => m.ResurrectionId);
        var getsUp = new Dictionary<uint, uint>();
        var last = new List<uint>();
        foreach (var placed in places.Select(p => p.Monster).Distinct())
        {
            var at = placed;
            while (rising.TryGetValue(at, out var up) && up != 0 && rising.ContainsKey(up) && getsUp.TryAdd(at, up)) at = up;
            if (!getsUp.ContainsKey(at)) last.Add(at);
            else if (getsUp.TryGetValue(at, out var next) && rising.GetValueOrDefault(next) == 0) last.Add(next);
        }

        var met = places.Select(p => p.Monster).Concat(getsUp.Values).Concat(inDungeons.Keys).ToHashSet();
        var monsters = source.Monsters.Where(m => met.Contains(m.Id) && m.Type is (EEntityType.MONSTER or EEntityType.NPC or EEntityType.STONE)).DistinctBy(m => m.Id).OrderBy(m => m.Id).ToList();
        var known = monsters.Select(m => m.Id).ToHashSet();
        places.RemoveAll(p => !known.Contains(p.Monster));

        // who only lives in a dungeon may never leave anything there (noDrops, a wave, one that gets up again)
        var dropping = last.Concat(droppingThere).ToHashSet();
        dropping.IntersectWith(known);
        var drops = monsters.Where(m => dropping.Contains(m.Id)).SelectMany(m => DropChances.Rows(source.Drops, source.Options, m, m.Level)).Concat(DropChances.Common(source.Drops, source.Options)).Where(d => source.ItemManager.GetItem(d.Item) is not null).ToList();
        var questDrops = QuestDrops(source, dropping);
        // Who comes with a building of guild land is somewhere once it can be put up, and with him there may be more to get, its materials among it.
        // It only grows, so asking again until nothing changes ends, and no building stands on what only its own NPC gives.
        List<ShopRow> shops;
        HashSet<uint> obtainable;
        while (true)
        {
            shops = Shops(source, known);
            obtainable = Obtainable(source, known, drops, shops, questDrops.Select(d => d.Item));
            var come = Brought(source, obtainable).Where(npc => !known.Contains(npc))
                .SelectMany(npc => source.Monsters.Where(m => m.Id == npc && m.Type == EEntityType.NPC).Take(1)).ToList();
            if (come.Count == 0) break;
            monsters = [.. monsters.Concat(come).DistinctBy(m => m.Id).OrderBy(m => m.Id)];
            known.UnionWith(come.Select(m => m.Id));
        }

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
            ("monsters", [.. monsters.Select(m => Monster(m, source, inDungeons.GetValueOrDefault(m.Id), getsUp.TryGetValue(m.Id, out var up) ? up : null))]),
            ("skills", [.. skills.Select(s => Skill(s, learnable.Contains(s.Id)))]),
            ("maps", [.. source.Maps.OrderBy(m => m.Id).Select(m => new { m.Id, m.Width, m.Height })]),
            ("places", places),
            ("drops", drops),
            ("questDrops", [.. questDrops]),
            ("dungeons", [.. dungeons]),
            ("shops", [.. shops]),
            // a recipe that takes or gives what does not go out stays in whole
            ("brewing", [.. Brews(source, known).Where(b => b.Recipe.Ingredients.All(i => GoesOut(i.Item)) && GoesOut(b.Recipe.Item))
                .OrderBy(b => b.Person.Npc).ThenBy(b => b.Recipe.Item).ThenBy(b => b.Recipe.Id, StringComparer.Ordinal).Select(b => Recipe(source.Brewing!, b.Person, b.Recipe))]),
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
            .. source.Options.Skills.WardAndBoost.Enabled ? [(WardsFile, [.. Wards(source.Options.Skills.WardAndBoost, obtainable, includeUnobtainable)])] : Array.Empty<(string, IReadOnlyList<object>)>(),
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

    private static object Monster(MonsterData monster, WikiSource source, IReadOnlyList<InDungeon>? dungeons, uint? risesInto) => new
    {
        monster.Id, Name = monster.TranslatedName, Dungeons = dungeons, RisesInto = risesInto, Kind = monster.Type, Rank = (EMonsterLevel)monster.Rank, monster.Level, Health = monster.Hp,
        Damage = new { Min = monster.DamageRange.ElementAtOrDefault(0), Max = monster.DamageRange.ElementAtOrDefault(1) },
        Defence = monster.Defence, monster.Experience, Yang = new { Min = RatesOptions.Scale(monster.MinGold, source.Options.Rates.GoldAmount), Max = RatesOptions.Scale(monster.MaxGold, source.Options.Rates.GoldAmount) },
        Recovery = new { Seconds = monster.RegenDelay, Percent = monster.RegenPercentage }, Fights = monster.BattleType,
        // how it fights: only a monster walks and hits
        AttackSeconds = monster.Type == EEntityType.MONSTER ? AttackSeconds(monster, source) : null, Movement = monster.Type == EEntityType.MONSTER ? Entity.LimitPoint(monster.MoveSpeed, Entity.MONSTER_SPEED_LIMIT) : (int?)null,
        Reach = monster.Type == EEntityType.MONSTER ? monster.AttackRange : (int?)null, Sight = monster.AiFlag.HasFlag(EAiFlags.AGGRESSIVE) ? SimpleBehaviour.SightOf(monster) : (int?)null,
        Races = Words((ERaceFlags)monster.RaceFlag), Behaviour = Words(monster.AiFlag),
        // only what the server does something with
        Immunities = new[] { (Entity.ImmuneStun, "STUN"), (Entity.ImmuneSlow, "SLOW") }.Where(i => (monster.ImmuneFlag & i.Item1) != 0).Select(i => i.Item2),
        // a weakness is a negative number in a byte
        Resistances = Resistances.Zip(monster.Resists, (name, value) => (name, value)).Where(r => r.value != 0).ToDictionary(r => r.name, r => (int)(sbyte)r.value)
    };

    /// <summary>The time between two hits, as <see cref="MonsterEntity.AttackInterval"/> (the same function, with the realm's floor): without its attack motion in the data, the server's own default</summary>
    private static double? AttackSeconds(MonsterData monster, WikiSource source)
    {
        var motion = source.Animations.GetAnimation(monster.Id, AnimationType.ATTACK, AnimationSubType.GENERAL);
        var battle = source.Options.Battle;
        return Math.Round(MonsterEntity.IntervalOf(battle.MobAttackSpeed, battle.MinAttackIntervalMs, Entity.LimitPoint(monster.AttackSpeed, Entity.MONSTER_SPEED_LIMIT),
            MonsterEntity.AttackIntervalOf(motion, monster.AttackSpeed, out _), motion?.MotionDuration ?? 0).TotalSeconds, 2);
    }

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

    /// <summary>Whole cells of a grid of <see cref="SpotCells"/> by <see cref="SpotCells"/> over the map, in game units from its north-west corner, and what appears in them</summary>
    /// <param name="RespawnMin">Seconds</param>
    internal sealed record Spot(uint Map, int Left, int Top, int Width, int Height, int RespawnMin, int RespawnMax, IReadOnlyList<SpotMonster> Monsters);

    internal sealed record SpotMonster(uint Monster, double Count);

    /// <summary>
    /// Where monsters appear, for a map to look at and not for a bot to follow: every rectangle of the spawn files grows to whole cells, and the ones that end up
    /// on the same cells are one row, so neither the points nor how many there are can be read back. A monster that is on the same cells everywhere, a boss, is left
    /// out (<see cref="Places"/> counts points, and this cells), and with it everything that appears at its side: the guards would give the place away. A person is easy to find on purpose.
    /// </summary>
    private static IEnumerable<Spot> Spots(WikiSource source, WikiMap map, HashSet<uint> known)
    {
        var people = source.Monsters.Where(m => m.Type == EEntityType.NPC).Select(m => m.Id).ToHashSet();
        var rows = map.Spawns.Select(s => (Cells: Cells(map, s), s.RespawnTime, Monsters: Spawned(source, s).Where(m => known.Contains(m.Monster)).ToList())).ToList();
        // What goes away can leave another monster with a single place, so it is asked again until nothing changes.
        HashSet<uint> single;
        do
        {
            single = rows.SelectMany(r => r.Monsters.Select(m => (m.Monster, r.Cells))).Distinct().CountBy(m => m.Monster)
                .Where(m => m.Value == 1 && !people.Contains(m.Key)).Select(m => m.Key).ToHashSet();
        } while (rows.RemoveAll(r => r.Monsters.Exists(m => single.Contains(m.Monster))) > 0);

        var (across, down) = ((int)map.Width * CellsPerSquare * UnitsPerCell / SpotCells, (int)map.Height * CellsPerSquare * UnitsPerCell / SpotCells);
        return rows.Where(r => r.Monsters.Count > 0).GroupBy(r => r.Cells).OrderBy(g => g.Key.Top).ThenBy(g => g.Key.Left).ThenBy(g => g.Key.Bottom).ThenBy(g => g.Key.Right).Select(g => new Spot(
            map.Id, g.Key.Left * across, g.Key.Top * down, (g.Key.Right - g.Key.Left) * across, (g.Key.Bottom - g.Key.Top) * down, g.Min(r => r.RespawnTime), g.Max(r => r.RespawnTime),
            [.. g.SelectMany(r => r.Monsters).GroupBy(m => m.Monster).OrderBy(m => m.Key).Select(m => new SpotMonster(m.Key, Math.Round(m.Sum(x => x.Count), 2)))]));
    }

    /// <summary>The cells of the grid that the rectangle of a spawn touches; at least one whole cell, also for a single point</summary>
    private static (int Left, int Top, int Right, int Bottom) Cells(WikiMap map, SpawnPoint spawn)
    {
        var (left, right) = Side(spawn.X, spawn.RangeX, map.Width);
        var (top, bottom) = Side(spawn.Y, spawn.RangeY, map.Height);
        return (left, top, right, bottom);

        static (int From, int To) Side(int at, int range, uint squares)
        {
            var size = Math.Max(1, squares * CellsPerSquare);
            var from = (int)Math.Clamp((at - (long)range) * SpotCells / size, 0, SpotCells - 1);
            return (from, (int)Math.Clamp(((at + (long)range) * SpotCells + size - 1) / size, from + 1, SpotCells));
        }
    }

    private static uint[] Members(WikiSource source, uint group) =>
        source.Groups.TryGetValue(group, out var found) ? [found.Leader, .. found.Members.Select(m => m.Id)] : [];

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

    /// <summary>The NPCs of the buildings that can be put up: the materials can be had, and a building of the group it needs can be put up too</summary>
    private static IEnumerable<uint> Brought(WikiSource source, HashSet<uint> obtainable)
    {
        var left = source.Buildings?.Buildings!.Select(b => b!).ToList() ?? [];
        var up = new List<Building>();
        bool CanGoUp(Building b) => (b.Materials ?? []).All(m => obtainable.Contains(m!.Item)) && (b.NeedsGroup is null || up.Exists(o => o.Group == b.NeedsGroup));
        for (List<Building> next; (next = left.FindAll(CanGoUp)).Count > 0; left = [.. left.Except(next)]) up.AddRange(next);
        return up.Where(b => b.Npc != 0).Select(b => b.Npc).Distinct();
    }

    /// <summary>The recipes of the persons who are somewhere</summary>
    private static IEnumerable<(Brewer Person, BrewRecipe Recipe)> Brews(WikiSource source, HashSet<uint> known) => source.Brewing is not { } file ? [] :
        file.Persons.Where(p => known.Contains(p.Npc)).SelectMany(p => p.Recipes.Select(id => (p, file.Recipes.Find(r => r.Id == id)!)));

    private static object Recipe(BrewingFile file, Brewer person, BrewRecipe recipe) => new
    {
        person.Npc, recipe.Item, recipe.Count, recipe.Chance, recipe.Yang, Level = Math.Max(person.Level, recipe.Level),
        Quest = person.Quest.Length > 0 ? person.Quest : null, Ingredients = recipe.Ingredients.Select(i => new { i.Item, i.Count }),
        // a dew: one of the strengths and one of the times are drawn, each step with its share of 100
        Dew = recipe.Dew is { } dew ? new { Bonus = (EApplyType)dew.Apply, dew.Strengths, file.Seconds, file.Shares } : null
    };

    /// <summary>The seventh and eighth skills, which have no row in the skill table. As a skill with a book, one whose manual nobody can get stays in</summary>
    private static IEnumerable<object> Wards(WardAndBoostOptions options, HashSet<uint> obtainable, bool all)
    {
        uint? Out(uint item) => item != 0 && (all || obtainable.Contains(item)) ? item : null;
        var levels = Enumerable.Range(1, (int)PlayerSkills.SKILL_MAX_LEVEL);
        return WardAndBoost.All.Index().SelectMany(row => new[]
            {
                (Id: row.Item.Ward, Kind: "ward", row.Item.Skill, Class: (EPlayerClass?)null, Max: options.WardMaxPercent, Manual: options.WardManualId, Book: options.WardBookId),
                // only the one of the own path
                (Id: row.Item.Boost, Kind: "boost", row.Item.Skill, Class: (EPlayerClass)(row.Index / 2), Max: options.BoostMaxPercent, Manual: options.BoostManualId, Book: options.BoostBookId)
            })
            .Where(x => all || Out(x.Manual) is not null).OrderBy(x => x.Id).Select(x => new
            {
                Id = (uint)x.Id, Name = GrandMasterTraining.NameOf(x.Id), x.Kind, Skill = (uint)x.Skill, x.Class, MaxLevel = levels.Count(),
                // % of the damage, as WardAndBoost.Damage
                Shares = levels.Select(l => Math.Round(x.Max * (int)SkillFormula.ClassSkillK(l, 100) / 125.0, 2)),
                Manual = Out(x.Manual), Book = Out(x.Book), SoulStonePlus = Out(options.SoulStonePlusId)
            });
    }

    /// <summary>
    /// Every way the server's data has of making one item out of others, or of giving one for nothing (a prize): what is needed, and what comes.
    /// Where an NPC does it, he has to be somewhere. Left out: the prize of a quiz, which the staff names on the spot
    /// </summary>
    private static IEnumerable<(uint[] Needs, uint Gives)> Ways(WikiSource source, HashSet<uint> known)
    {
        // the blacksmith
        foreach (var item in source.Items.Where(i => i.UpgradeId != 0))
            if (source.Refine.Rows.TryGetValue(item.UpgradeSet, out var upgrade)) yield return ([item.Id, .. upgrade.Materials.Select(m => m.Vnum)], item.UpgradeId);
        foreach (var (_, recipe) in Brews(source, known)) yield return ([.. recipe.Ingredients.Select(i => i.Item)], recipe.Item);
        foreach (var box in source.Items)
            foreach (var entry in source.Chests?.Get(box.Id)?.Entries.Where(e => e.Kind == BoxKind.Item) ?? [])
                yield return ([box.Id], entry.Vnum);
        for (var stone = ItemUseHandler.FIRST_PLAIN_STONE; stone <= ItemUseHandler.LAST_PLAIN_STONE; stone++) yield return ([ItemUseHandler.SPIRIT_STONE_BAG], stone);
        foreach (var item in (source.Quests ?? []).SelectMany(q => q.Script.Pays).SelectMany(p => p.Reward.Items)) yield return ([], item.Item);
        foreach (var item in (source.Dungeons ?? []).SelectMany(d => d.Prize?.ItemList ?? [])) yield return ([], item.Item);
        if (source.Fishing is { } fishing)
        {
            var biting = fishing.Places.SelectMany(p => p.Fish.Concat(p.FishWithBook ?? [])).Where(f => f.Weight > 0).Select(f => f.Fish).ToHashSet();
            foreach (var rod in fishing.Rods)
                foreach (var fish in fishing.Fish.Where(f => biting.Contains(f.Id))) yield return ([rod], fish.Item);
            foreach (var row in fishing.Grill) yield return ([row.From], row.To);
            if (known.Contains(fishing.Fisherman))
                for (var i = 1; i < fishing.Rods.Count; i++) yield return ([fishing.Rods[i - 1]], fishing.Rods[i]);
        }

        if (source.Mining is { } mining)
        {
            foreach (var pickaxe in mining.Pickaxes)
                foreach (var vein in mining.Places.SelectMany(p => p.Kinds).Where(k => k.Weight > 0)) yield return ([pickaxe], vein.Ore);
            if (mining.Ores.Any(o => known.Contains(o.Smelter)))
            {
                foreach (var ore in mining.Ores)
                {
                    if (!ore.NeedsStone || mining.SpiritStones.Count == 0) yield return ([ore.Ore], ore.Refined);
                    else foreach (var stone in mining.SpiritStones) yield return ([ore.Ore, stone], ore.Refined);
                }
            }

            if (known.Contains(mining.PickaxeNpc))
                for (var i = 1; i < mining.Pickaxes.Count; i++) yield return ([mining.Pickaxes[i - 1]], mining.Pickaxes[i]);
        }

        if (source.Alchemist is { } alchemist && alchemist.Npcs.Exists(known.Contains))
        {
            yield return ([], alchemist.Fragment);
            if (alchemist.Crystal is { } crystal) yield return ([alchemist.Fragment], crystal.Item);
        }

        var marriage = source.Options.Marriage;
        if (marriage.IsOpen && marriage.OldLadyNpcs.Any(known.Contains))
        {
            yield return ([marriage.EngagementRing], marriage.WeddingRing);
            if (marriage.GuestGiftCount > 0) yield return ([marriage.EngagementRing], marriage.GuestGift);
        }
    }

    /// <summary>What drops, is sold or comes some other way (<see cref="Ways"/>) out of what can be had too. A command can give others: the data does not say so.</summary>
    private static HashSet<uint> Obtainable(WikiSource source, HashSet<uint> known, List<DropRow> drops, List<ShopRow> shops, IEnumerable<uint> ofQuests)
    {
        var found = drops.Select(d => d.Item).Concat(shops.SelectMany(s => s.Items).Select(i => i.Item)).Concat(ofQuests).ToHashSet();
        var ways = Ways(source, known).Where(w => source.ItemManager.GetItem(w.Gives) is not null).ToList();
        int before;
        do
        {
            before = found.Count;
            foreach (var (needs, gives) in ways)
                if (!found.Contains(gives) && needs.All(found.Contains)) found.Add(gives);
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
        Blacksmiths = source.Refine.Blacksmiths.Order(),
        // only when the server does it: without this, the recovery of the table is a number that nobody sees in the game
        MonsterRecovery = source.Options.Battle.MonsterRegen
            ? new { IdleSeconds = Math.Max(1, source.Options.Battle.MonsterRegenIdleSeconds), Stones = source.Options.Battle.MonsterRegenStones } : null
    };

    internal sealed record InDungeon(string Dungeon, int Floor);

    internal sealed record DungeonRow(string Id, TextPair Name, int MinLevel, int MaxLevel, int MinPlayers, int MaxPlayers, int TimeLimitSeconds, int Deaths,
        uint Npc, int? WaitMinutes, uint? SharedStone, int Floors, IReadOnlyList<DungeonStep> Steps);

    internal sealed record DungeonStep(int Floor, DungeonGoal Goal, int? LimitSeconds, int RestSeconds, IReadOnlyList<DungeonMonster> Monsters);

    internal sealed record DungeonGoal(string Kind, IReadOnlyList<uint>? Monsters = null, IReadOnlyList<int>? Kills = null, uint? Item = null);

    /// <param name="Count">On average, at once; for a wave, in each wave; null for one that only gets up, or an NPC the step names</param>
    internal sealed record DungeonMonster(uint Monster, double? Count, string From);

    /// <summary>
    /// The dungeons that are on; the monsters and people of each, with the floors they are on; and those that can leave something there. No coordinates go out.
    /// A floor is a run of steps that begin at the same place.
    /// </summary>
    private static (List<DungeonRow> Rows, Dictionary<uint, List<InDungeon>> Where, HashSet<uint> Dropping) Dungeons(WikiSource source)
    {
        var rows = new List<DungeonRow>();
        var rising = source.Monsters.ToDictionary(m => m.Id, m => m.ResurrectionId);
        var where = new Dictionary<uint, List<InDungeon>>();
        var dropping = new HashSet<uint>();
        foreach (var file in (source.Dungeons ?? []).OrderBy(d => d.Id, StringComparer.Ordinal))
        {
            var noDrops = (file.NoDrops ?? []).ToHashSet();
            var rises = file.RisesByVnum();
            var steps = new List<DungeonStep>();
            var (floor, at) = (0, (DungeonPoint?)null);
            var stone = file.SharedFloor is { Stone: not 0 } shared ? shared.Stone : (uint?)null;
            if (file.SharedFloor is { Npc: not 0 } keeper) Meet(keeper.Npc, file.Id, 0);
            if (stone is { } first) // on the open map, with the map's own rules
            {
                Meet(first, file.Id, 0);
                dropping.Add(first);
            }

            foreach (var phase in file.PhaseList)
            {
                if (phase.At != at) (floor, at) = (floor + 1, phase.At);
                var found = new List<(uint Monster, double? Count, string From, bool Drops)>();
                foreach (var line in phase.Spawn ?? []) found.AddRange(Line(line, "start", true));
                if (phase.TrueOne is { } hidden) found.Add((hidden.Monster, hidden.Places?.Count ?? 1, "start", true)); // one stands at every place, all alike
                foreach (var line in phase.Waves?.Spawn ?? []) found.AddRange(Line(line, "wave", phase.Waves!.Drops));
                // the help of a boss carries nothing
                foreach (var t in phase.Thresholds ?? []) found.AddRange(Line(new PhaseSpawn(t.Monster, 0, 0, t.Count, t.Group), "threshold", false));
                // one that falls gets up as another, which leaves what the fallen one would have
                for (var i = 0; i < found.Count && found.Count < 500; i++)
                {
                    var up = RisesInto(found[i].Monster);
                    if (up != 0 && !found.Exists(f => f.Monster == up && f.From == "rise")) found.Add((up, null, "rise", found[i].Drops));
                }

                found.AddRange((phase.Objects ?? []).Select(o => (o.Npc, (double?)1, "object", false)));
                if (phase.GoOn is { Npc: not 0 } goOn) found.Add((goOn.Npc, null, "npc", false));
                found.AddRange((phase.Smiths?.DrawnFrom ?? []).Select(s => (s.Npc, (double?)null, "npc", false)));

                foreach (var f in found)
                {
                    Meet(f.Monster, file.Id, floor);
                    if (f.Drops && !noDrops.Contains(f.Monster) && RisesInto(f.Monster) == 0) dropping.Add(f.Monster);
                }

                steps.Add(new(floor, Goal(phase), phase.LimitSeconds, phase.RestSeconds, [.. found.GroupBy(f => (f.Monster, f.From))
                    .OrderBy(g => g.Key.Monster).ThenBy(g => g.Key.From, StringComparer.Ordinal)
                    .Select(g => new DungeonMonster(g.Key.Monster, g.Any(f => f.Count is not null) ? Math.Round(g.Sum(f => f.Count ?? 0), 2) : null, g.Key.From))]));
            }

            var entry = file.Entry;
            rows.Add(new(file.Id, new TextPair(file.NameIn(API.Language.Pt), file.NameIn(API.Language.En)), entry.MinLevel, entry.MaxLevel, entry.MinPlayers, entry.MaxPlayers,
                file.TimeLimitSeconds, file.Deaths, entry.Npc, entry.Wait, stone, floor, steps));

            uint RisesInto(uint monster) => rises.GetValueOrDefault(monster, rising.GetValueOrDefault(monster)) is var up && rising.ContainsKey(up) ? up : 0;
        }

        return (rows, where, dropping);

        void Meet(uint monster, string dungeon, int floor)
        {
            if (!where.TryGetValue(monster, out var list)) where[monster] = list = [];
            if (!list.Contains(new(dungeon, floor))) list.Add(new(dungeon, floor));
        }

        IEnumerable<(uint Monster, double? Count, string From, bool Drops)> Line(PhaseSpawn line, string from, bool drops) =>
            line.Group != 0
                ? Members(source, line.Group).Select(m => (m, (double?)line.Count, from, drops))
                : line.Kinds.Select(m => (m, (double?)((double)line.Count / line.Kinds.Count), from, drops));
    }

    private static DungeonGoal Goal(DungeonPhase phase) =>
        phase.GoOn is not null ? new("goOn")
        : phase.Until.Kind switch
        {
            PhaseEnd.EndKind.All => new("killAll"),
            PhaseEnd.EndKind.Vnum => new("kill", [phase.Until.Vnum]),
            PhaseEnd.EndKind.Vnums => new("kill", [.. phase.Until.Listed()]),
            PhaseEnd.EndKind.True => new("findTheTrueOne", [phase.TrueOne!.Monster]),
            PhaseEnd.EndKind.Kills => new("kills", Kills: phase.Until.Kills),
            _ => Use(phase, phase.Until.Used!)
        };

    /// <summary>What the player has to find out stays in: which key is the true one, and which of different objects takes it</summary>
    private static DungeonGoal Use(DungeonPhase phase, PhaseUsed used) => new("use",
        used.On == 0 || phase.Objects?.Select(o => o.Npc).Distinct().Count() > 1 ? null : [used.On],
        Item: phase.Keys?.Any(k => k.False) == true ? null : used.Item);

    /// <param name="Percent">As the script writes it, for each kill by the one who is in the step; no rate or bonus changes it</param>
    /// <param name="Max">He gets no more once he holds this many</param>
    internal sealed record QuestDropRow(string Quest, TextPair Name, string Rule, uint Item, int Percent, int Max, IReadOnlyList<uint> Monsters, bool? Seasonal, bool Tradeable);

    /// <summary>The <c>drop</c> lines of the quests that run, for the monsters that are exported (and those that count as the same: <c>Game:Quests:SameMonster</c>)</summary>
    private static List<QuestDropRow> QuestDrops(WikiSource source, HashSet<uint> dropping) =>
        [.. (source.Quests ?? []).SelectMany(q => q.Script.Steps.SelectMany(s => s.Drops).Select(d => (Quest: q, Drop: d)))
            .Where(x => source.ItemManager.GetItem(x.Drop.Item) is not null)
            // the data has no public date of a period, so its name (an event still to come, maybe) stays in
            .GroupBy(x => (x.Quest.Id, x.Drop.Item, x.Drop.Percent, x.Drop.Max, Seasonal: (x.Drop.During ?? x.Quest.Script.During) is null ? (bool?)null : true, x.Drop.Tradeable))
            .Select(g => new QuestDropRow(g.Key.Id, g.First().Quest.Script.Title, "quest", g.Key.Item, g.Key.Percent, g.Key.Max,
                [.. dropping.Where(m => g.Any(x => x.Drop.Monsters.Contains(source.Options.Quests.KindOf(m)))).Order()], g.Key.Seasonal, g.Key.Tradeable))
            .Where(r => r.Monsters.Count > 0)
            .OrderBy(r => r.Quest, StringComparer.Ordinal).ThenBy(r => r.Item).ThenBy(r => r.Percent).ThenBy(r => r.Max).ThenBy(r => r.Seasonal).ThenBy(r => r.Tradeable)];

    /// <summary>The names of the flags; one the server has no name for is left out: it does nothing with it.</summary>
    private static IEnumerable<string> Words<T>(T flags) where T : struct, Enum =>
        Enum.GetValues<T>().Where(f => Convert.ToUInt64(f, CultureInfo.InvariantCulture) != 0 && flags.HasFlag(f)).Select(f => f.ToString()).Distinct();
}
