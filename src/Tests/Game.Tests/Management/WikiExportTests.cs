using System.Text.Json;
using AwesomeAssertions;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Combat;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Game.Types.Monsters;
using Pallasite.API.Game.Types.Skills;
using Pallasite.Game;
using Pallasite.Game.Brewing;
using Pallasite.Game.Content;
using Pallasite.Game.Drops;
using Pallasite.Game.Dungeons;
using Pallasite.Game.Lands;
using Pallasite.Game.Mining;
using Pallasite.Game.Extensions;
using Pallasite.Game.PlayerUtils;
using Pallasite.Game.Quest.Files;
using Pallasite.Game.Services;
using Pallasite.Game.Shops;
using Pallasite.Game.World.AI;
using Pallasite.Game.World.Entities;
using Pallasite.WikiExportTool;

namespace Game.Tests;

/// <summary>The export for a wiki, with made-up data: the numbers are the server's and what players must not see stays in.</summary>
public sealed class WikiExportTests : IDisposable
{
    private readonly string _server = Directory.CreateTempSubdirectory("wiki-export-").FullName;
    private int _items, _skills; // left out by the last export
    private string Data => Path.Combine(_server, "data");

    public WikiExportTests() => Directory.CreateDirectory(Path.Combine(Data, "maps", "secret_folder"));

    private string _output => _server + "-out";

    public void Dispose()
    {
        Directory.Delete(_server, recursive: true);
        if (Directory.Exists(_output)) Directory.Delete(_output, recursive: true);
    }

    private void Write(string file, string text) => File.WriteAllText(Path.Combine(Data, file), text);

    private static ItemData Item(uint id, uint upgrade = 0, ushort set = 0, ESkill? teaches = null) => new()
    {
        Id = id, Name = "internal" + id, TranslatedName = "Item " + id, Size = 1, BuyPrice = 100, SellPrice = 50, UpgradeId = upgrade, UpgradeSet = set,
        AntiFlags = (uint)(EAntiFlags.SHAMAN | EAntiFlags.GIVE), WearFlags = (uint)EWearFlags.WEAPON,
        Limits = [new ItemLimitData { Type = (byte)ELimitType.LEVEL, Value = 30 }, new ItemLimitData()],
        Applies = [new ItemApplyData { Type = (byte)EApplyType.STR, Value = unchecked((uint)-3) }, new ItemApplyData()], Values = [(int)(teaches ?? 0), 1, 2, 3, 4, 5], Type = (byte)(teaches is null ? EItemType.WEAPON : EItemType.SKILLBOOK)
    };

    private static MonsterData Monster(uint id, EEntityType type = EEntityType.MONSTER, uint dropItem = 0, uint risesInto = 0) => new()
    {
        ResurrectionId = risesInto,
        Id = id, Name = "internal" + id, TranslatedName = "Monster " + id, Folder = "model_folder", Type = type, Rank = (byte)EMonsterLevel.KNIGHT, Level = 20,
        Hp = 1000, MinGold = 10, MaxGold = 20, DamageRange = [5, 9], BattleType = EBattleType.MELEE, AiFlag = EAiFlags.AGGRESSIVE, AttackSpeed = 120, MoveSpeed = 300, AttackRange = 175, RaceFlag = (uint)ERaceFlags.ORC, ImmuneFlag = 1 | 4,
        Resists = [10, 0, 0, 236, 0, 0, 0, 0, 0, 0, 0], DropItemId = dropItem
    };

    private async Task<Dictionary<string, List<JsonElement>>> BuildAsync(int itemRate = 100, int yangRate = 100, bool all = false, bool yangItem = false, bool spots = false,
        DungeonFile[]? dungeons = null, QuestDefinition[]? quests = null, BrewingFile? brewing = null, Func<GameOptions, GameOptions>? change = null,
        uint risesInto = 0, MiningFile? mining = null, BuildingFile? buildings = null)
    {
        var token = TestContext.Current.CancellationToken;
        using var files = new PhysicalFileProvider(Data);
        ItemData[] items = [.. yangItem ? [Item(1)] : Array.Empty<ItemData>(), Item(10, 11, 1), Item(11, 13, 2), Item(12, 14, 3), Item(13), Item(14), Item(20), Item(28030), Item(28130), Item(50, teaches: ESkill.COMBO), Item(99, 13, 1)];
        SkillData Skill(ESkill id, ESkillCategoryType type, ESkillFlags flags = 0) => new() { Id = id, Name = "Skill", Type = type, Flags = flags };
        SkillData[] skills = [Skill(ESkill.THREE_WAY_CUT, ESkillCategoryType.WARRIOR_SKILLS), Skill(ESkill.LEADERSHIP, ESkillCategoryType.PASSIVE_SKILLS, ESkillFlags.DISABLE_BY_POINT_UP),
            Skill(ESkill.COMBO, ESkillCategoryType.PASSIVE_SKILLS, ESkillFlags.DISABLE_BY_POINT_UP), Skill(ESkill.HORSE_CHARGE, ESkillCategoryType.HORSE_SKILLS), Skill(ESkill.MINING, ESkillCategoryType.PASSIVE_SKILLS)];
        var manager = Substitute.For<IItemManager>();
        manager.GetItem(Arg.Any<uint>()).Returns(c => items.FirstOrDefault(i => i.Id == c.Arg<uint>()));
        var options = new GameOptions { Drops = { MetinStones = [new MetinStoneDrop(8001, 50, [60, 40])], SpiritStones = [28030] }, Rates = { Exp = [new() { From = 1, Rate = 250 }], Item = itemRate, GoldAmount = yangRate, GoldDrop = yangRate }, Battle = { MonsterRegen = _recovers, MinAttackIntervalMs = _floorMs } };
        options = change?.Invoke(options) ?? options;
        var parser = new ParserService(NullLoggerFactory.Instance, files);
        var drops = new DropProvider(NullLogger<DropProvider>.Instance, Options.Create(options), manager, parser, files, new Random(1));
        await drops.LoadAsync(token);
        var refine = new RefineTables(NullLogger<RefineTables>.Instance, files);
        await refine.LoadAsync(token);
        var bonuses = new ItemAttributeTables(NullLogger<ItemAttributeTables>.Instance, files);
        await bonuses.LoadAsync(token);
        var shops = new TsvShopProvider(files, NullLogger<TsvShopProvider>.Instance);
        await shops.LoadAsync(token);
        var experience = new ExperienceManager(NullLogger<ExperienceManager>.Instance, files);
        await experience.LoadAsync(token);
        var groups = new SpawnGroupProvider(parser, files);
        var animations = Substitute.For<IAnimationManager>();
        animations.GetAnimation(101, AnimationType.ATTACK, AnimationSubType.GENERAL).Returns(new Animation(1.5f, 0, 0, 0));
        var source = new WikiSource(manager, items,
            [Monster(101, dropItem: 20, risesInto: risesInto), Monster(102), Monster(8001, EEntityType.STONE), Monster(9001, EEntityType.NPC), Monster(500), Monster(10001, EEntityType.WARP),
                .. buildings is null ? [] : new[] { Monster(20301, EEntityType.NPC) }, .. dungeons is null ? [] : new[] { Monster(601), Monster(602), Monster(603), Monster(604), Monster(605), Monster(606), Monster(607) }], animations, skills, drops, refine, bonuses, shops, experience,
            [new WikiMap(7, 3, 3, await new SpawnPointProvider(NullLogger<SpawnPointProvider>.Instance, parser, files).GetSpawnPointsForMapAsync("secret_folder"))],
            (await groups.GetSpawnGroupsAsync()).ToDictionary(g => g.Id), (await groups.GetSpawnGroupCollectionsAsync()).ToDictionary(g => g.Id), options, dungeons, quests, Brewing: brewing, Mining: mining, Buildings: buildings);
        var (built, _leftOutItems, _leftOutSkills) = WikiExport.Build(source, all, spots);
        (_items, _skills) = (_leftOutItems, _leftOutSkills);
        return built.ToDictionary(f => f.File, f => f.Rows.Select(r => JsonSerializer.SerializeToElement(r, r.GetType(), Program.Json)).ToList());
    }

    private void Fill()
    {
        // two groups with the same chance, one of them with two wolves; one alone in the centre; a metin; the seller
        Write("maps/secret_folder/regen.txt", "r\t10\t11\t5\t5\t0\t0\t30s\t100\t1\t900\nm\t384\t385\t5\t5\t0\t0\t90s\t100\t1\t101\n");
        Write("maps/secret_folder/stone.txt", "m\t700\t701\t5\t5\t0\t0\t1h\t100\t1\t8001\n");
        Write("maps/secret_folder/npc.txt", "m\t702\t13\t0\t0\t0\t1\t1s\t100\t1\t9001\nm\t5\t5\t0\t0\t0\t1\t1s\t100\t1\t10001\n");
        Write("group.txt", "Group\ta\n{\n\tLeader\tx\t101\n\tVnum\t50\n\t1\tx\t101\n}\nGroup\tb\n{\n\tLeader\tx\t101\n\tVnum\t51\n}\n");
        Write("group_group.txt", "Group\tc\n{\n\tVnum\t900\n\t1\t50\t1\n\t2\t51\t1\n}\n");
        Write("mob_drop_item.txt",
            "Group\ta\n{\n\ttype\tdrop\n\tmob\t101\n\t1\t10\t1\t10\n}\nGroup\tb\n{\n\ttype\tkill\n\tmob\t101\n\tkill_drop\t4\n\t1\t20\t1\t30\t0\n\t2\t12\t1\t10\t0\n}\n" +
            "Group\tc\n{\n\ttype\tlimit\n\tmob\t101\n\tlevel_limit\t25\n\t1\t20\t2\t50\n}\nGroup\td\n{\n\ttype\tdrop\n\tmob\t500\n\t1\t99\t1\t100\n}\n");
        Write("common_drop_item.txt", "PAWN\n1\t15\t0.08\t10\t1000\n");
        Write("shops.tsv", "vnum\tname\tnpc_vnum\n1\tseller\t9001\n2\tnobody\t9999\n");
        Write("shop_items.tsv", "shop_vnum\titem_vnum\tcount\n1\t20\t5\n1\t50\t1\n2\t99\t1\n");
        Write("refine_proto.txt", "1 5000 60 20 2\n2 5000 60 99 1\n3 5000 60\n");
        Write("refine_scrolls.txt", "20 blessing\n");
        Write("item_attr.txt", "STR 3 2 4 6 8 12 5 0 0 0 0 0 4 0\n");
        Write("exp.csv", "300\n800\n");
    }

    /// <summary>13 is only brewed, out of what is sold; 99 only by one who is nowhere.</summary>
    [Fact]
    public async Task WhatIsBrewedCanBeHadAndItsRecipeGoesOutAsync()
    {
        Fill();
        var brewing = new BrewingFile
        {
            Persons = [new Brewer { Npc = 9001, Recipes = ["belt"] }, new Brewer { Npc = 9999, Recipes = ["far"] }],
            Recipes =
            [
                new BrewRecipe { Id = "belt", Item = 13, Chance = 40, Yang = 700, Ingredients = [new() { Item = 20, Count = 3 }] },
                new BrewRecipe { Id = "far", Item = 99, Ingredients = [new() { Item = 20 }] }
            ]
        };

        var files = await BuildAsync(brewing: brewing);

        files["brewing"].Single().ToString().Should().Be("""{"npc":9001,"item":13,"count":1,"chance":40,"yang":700,"level":0,"ingredients":[{"item":20,"count":3}]}""");
        files["items"].Select(i => i.GetProperty("id").GetUInt32()).Should().Contain(13).And.NotContain(99);
    }

    /// <summary>
    /// 13 is smelted out of the ore 10, by one who comes with a building: its stone 12 can be had. With 13 itself as material, nothing ever puts
    /// it up.
    /// </summary>
    [Theory]
    [InlineData(12, true)]
    [InlineData(13, false)]
    public async Task AnNpcOfABuildingThatCanBePutUpIsSomewhereAsync(int material, bool built)
    {
        Fill();
        var mining = new MiningFile
        {
            Pickaxes = [20], Ores = [new OreKind { Ore = 10, Refined = 13, Smelter = 20301 }],
            Places = [new VeinPlace { Kinds = [new VeinKind { Ore = 10, Weight = 1 }] }]
        };
        var buildings = new BuildingFile([new Building(1, "alchemist", null, 0, [new Material((uint)material, 1)], Npc: 20301)]);

        var files = await BuildAsync(mining: mining, buildings: buildings);

        files["items"].Any(i => i.GetProperty("id").GetUInt32() == 13).Should().Be(built);
        files["monsters"].Any(m => m.GetProperty("id").GetUInt32() == 20301).Should().Be(built);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheWardsAndBoostsGoOutWithTheOptionOnAsync(bool on)
    {
        Fill();

        var files = await BuildAsync(change: o =>
        {
            o.Skills.WardAndBoost = new() { Enabled = on, WardManualId = 20, WardBookId = 10, BoostManualId = 99 };
            return o;
        });

        files.ContainsKey("wardsAndBoosts").Should().Be(on);
        if (!on) return;
        // the manual of the boosts cannot be had: only the eight wards
        var rows = files["wardsAndBoosts"];
        rows.Select(r => r.GetProperty("kind").GetString()).Should().HaveCount(8).And.OnlyContain(k => k == "ward");
        var first = rows[0];
        (first.GetProperty("id").GetUInt32(), first.GetProperty("name").GetString(), first.GetProperty("skill").GetUInt32()).Should()
            .Be(((uint)ESkill.WARD_SWORD_SPIN, "Ward Sword Spin", (uint)ESkill.SWORD_SPIN));
        var shares = first.GetProperty("shares").EnumerateArray().Select(s => s.GetDouble()).ToList();
        (shares.Count, shares[^1], first.GetProperty("manual").GetUInt32(), first.GetProperty("book").GetUInt32()).Should().Be((40, 30, 20u, 10u));
        first.TryGetProperty("class", out _).Should().BeFalse();
    }

    /// <summary>101 gets up as 102, which no spawn file has: 102 is met there and is the one that drops.</summary>
    [Fact]
    public async Task OneThatGetsUpAsAnotherLeavesNothingOnAnOpenMapAsync()
    {
        Fill();
        await File.AppendAllTextAsync(Path.Combine(Data, "mob_drop_item.txt"), "Group\tr\n{\n\ttype\tdrop\n\tmob\t102\n\t1\t14\t1\t10\n}\n", TestContext.Current.CancellationToken);

        var files = await BuildAsync(risesInto: 102);

        var dropping = files["drops"].Where(d => d.TryGetProperty("monster", out _)).Select(d => d.GetProperty("monster").GetUInt32()).Distinct();
        dropping.Should().BeEquivalentTo([102u, 8001u]);
        files["monsters"].Single(m => m.GetProperty("id").GetUInt32() == 101).GetProperty("risesInto").GetUInt32().Should().Be(102);
        files["monsters"].Select(m => m.GetProperty("id").GetUInt32()).Should().Contain(102);
    }

    [Fact]
    public async Task ChancesArePercentForEachKillAsync()
    {
        Fill();
        var drops = (await BuildAsync())["drops"].Select(d => (
            Monster: d.TryGetProperty("monster", out var m) ? m.GetUInt32() : 0, Item: d.GetProperty("item").GetUInt32(), Chance: d.GetProperty("chance").GetDouble(), Rule: d.GetProperty("rule").GetString(),
            Min: d.GetProperty("minLevel").GetUInt32())).ToList();
        drops.Should().Contain([
            (101u, 10u, 2.5, "each", 0u), // 10 in the file is 100,000 in 4,000,000
            (101u, 20u, 18.75, "oneOf", 0u), (101u, 12u, 6.25, "oneOf", 0u), // one kill in 4, by weight
            (101u, 20u, 50.0, "fromLevel", 25u),
            (0u, 10u, 0.02, "common", 1u)
        ]);
        // half the kills give a stone: +0 with a roll of 0 to 60 of 101, +1 with the others
        drops.Where(d => d.Monster == 8001).Should().Equal((8001u, 28030u, 30.19802, "oneOf", 0u), (8001u, 28130u, 19.80198, "oneOf", 0u));
    }

    /// <summary>The rate of the realm is in the numbers; the drops of a level group have none, and no chance passes 100 %.</summary>
    [Fact]
    public async Task TheRatesOfTheServerAreInTheNumbersAsync()
    {
        Fill();
        var files = await BuildAsync(itemRate: 300, yangRate: 200);
        double[] Chances(uint monster) => [.. files["drops"].Where(d => d.TryGetProperty("monster", out var m) && m.GetUInt32() == monster).Select(d => d.GetProperty("chance").GetDouble())];
        Chances(101).Should().Equal(7.5, 56.25, 18.75, 50);
        Chances(8001).Sum().Should().BeApproximately(100, 0.001); // 50 x3
        files["monsters"].First().GetProperty("yang").ToString().Should().Be("""{"min":20,"max":40}""");
        files["rules"].Single().GetProperty("yangChanceRate").GetInt32().Should().Be(200);
    }

    /// <summary>Yang in an item table (item number 1): its chance has the rate of the yang, not the rate of the items, and its amount the rate of the yang</summary>
    [Fact]
    public async Task YangOfATable_ShowsItsAmountAtTheYangRate_AndItsChanceWithoutTheItemRateAsync()
    {
        Fill();
        var file = Path.Combine(Data, "mob_drop_item.txt");
        // the yang in the three kinds of group: a drop group, a kill group and a level group
        var text = (await File.ReadAllTextAsync(file, TestContext.Current.CancellationToken))
            .Replace("\t2\t12\t1\t10\t0\n", "\t2\t1\t5\t10\t0\n", StringComparison.Ordinal)
            .Replace("\t1\t20\t2\t50\n", "\t1\t1\t3\t50\n", StringComparison.Ordinal);
        await File.WriteAllTextAsync(file, text + "Group\ty\n{\n\ttype\tdrop\n\tmob\t101\n\t1\t1\t10\t10\n}\n", TestContext.Current.CancellationToken);

        var files = await BuildAsync(itemRate: 300, yangRate: 200, yangItem: true);

        var rows = files["drops"].Where(d => d.TryGetProperty("monster", out var m) && m.GetUInt32() == 101 && d.GetProperty("item").GetUInt32() is 1 or 10)
            .Select(d => (Item: d.GetProperty("item").GetUInt32(), Count: d.GetProperty("count").GetUInt32(), Rule: d.GetProperty("rule").GetString())).ToList();
        // at x2: 10 -> 20 (drop group), 5 -> 10 (kill group), 3 -> 6 (level group); the item 10 keeps its count
        rows.Should().BeEquivalentTo([(10u, 1u, "each"), (1u, 20u, "each"), (1u, 10u, "oneOf"), (1u, 6u, "fromLevel")]);
        files["drops"].Single(d => d.TryGetProperty("monster", out var m) && m.GetUInt32() == 101 && d.GetProperty("item").GetUInt32() == 1 && d.GetProperty("rule").GetString() == "each")
            .GetProperty("chance").GetDouble().Should().Be(2.5, "x1 in its chance: the rate of the items (x3) is not in it");
    }

    /// <summary>The grade of a spirit stone for every roll there is</summary>
    [Fact]
    public void TheChanceOfAStoneGradeIsTheOneOfTheGame()
    {
        int[] counts = [0, 0, 0];
        for (var roll = 0; roll < DropProvider.StoneGradeRolls; roll++) counts[DropProvider.StoneGrade([60, 40], roll)]++;
        counts.Should().Equal(61, 40, 0);
    }

    [Fact]
    public async Task PlacesSayThePartOfTheMapAndNeverThePointAsync()
    {
        Fill();
        var files = await BuildAsync();
        var wolf = files["places"].Single(p => p.GetProperty("monster").GetUInt32() == 101);
        wolf.GetProperty("count").GetDouble().Should().Be(2.5);
        (wolf.GetProperty("respawnMin").GetInt32(), wolf.GetProperty("respawnMax").GetInt32()).Should().Be((30, 90));
        wolf.GetProperty("areas").EnumerateArray().Select(a => a.GetString()).Should().Equal("northwest", "centre");
        wolf.EnumerateObject().Select(p => p.Name).Should().BeEquivalentTo("map", "monster", "count", "respawnMin", "respawnMax", "areas");
        files["maps"].Single().ToString().Should().Be("""{"id":7,"width":3,"height":3}""");
    }

    [Fact]
    public async Task WhatNobodyCanMeetAndTheServersOwnNamesStayInAsync()
    {
        Fill();
        var files = await BuildAsync();
        // 102 and 500 are in no map: content still to come does not leak, nor what it drops, nor the shop of an NPC that is nowhere
        files["monsters"].Select(m => m.GetProperty("id").GetUInt32()).Should().Equal(101, 8001, 9001);
        files["drops"].Should().NotContain(d => d.GetProperty("item").GetUInt32() == 99);
        files["shops"].Should().ContainSingle().Which.ToString().Should().Be("""{"npc":9001,"items":[{"item":20,"count":5,"price":500},{"item":50,"count":1,"price":100}]}""");
        var all = string.Join('\n', files.Values.SelectMany(f => f).Select(r => r.ToString()));
        foreach (var kept in new[] { "secret_folder", "internal", "model_folder", "384", "385", "700", "701", "702" }) all.Should().NotContain(kept);
    }

    [Fact]
    public async Task FlagsAreWordsAndWhatCanBeHadIsMarkedAsync()
    {
        Fill();
        var files = await BuildAsync();
        var item = files["items"].First();
        item.GetProperty("restrictions").EnumerateArray().Select(r => r.GetString()).Should().Equal("SHAMAN", "GIVE");
        item.GetProperty("limits").ToString().Should().Be("""[{"type":"LEVEL","value":30}]""");
        item.GetProperty("bonuses").ToString().Should().Be("""[{"type":"STR","value":-3}]""");
        var monster = files["monsters"].First();
        monster.GetProperty("resistances").ToString().Should().Be("""{"sword":10,"bell":-20}""");
        monster.GetProperty("immunities").ToString().Should().Be("""["STUN"]""");
        files["scrolls"].Single().GetProperty("onFailure").GetString().Should().Be("Downgraded");
        files["bonuses"].Single().GetProperty("maxLevels").ToString().Should().Be("""{"weapon":5,"shield":4}""");
        var rules = files["rules"].Single();
        rules.GetProperty("experience").ToString().Should().Be("[300,800]");
        rules.GetProperty("rates").ToString().Should().Be("""[{"from":1,"percent":250}]""");
        rules.GetProperty("partyBonus").ToString().Should().Be("[12,18,26,40,53,70,100]");
    }

    private bool _recovers;
    private int _floorMs = 2000;

    /// <summary>The table has a recovery for every monster, and the server only does it with the option on: the export says which it is.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhetherMonstersRecoverIsInTheRulesAsync(bool on)
    {
        Fill();
        _recovers = on;
        var found = (await BuildAsync())["rules"].Single().TryGetProperty("monsterRecovery", out var recovery);
        found.Should().Be(on);
        if (on) (recovery.GetProperty("idleSeconds").GetInt32(), recovery.GetProperty("stones").GetBoolean()).Should().Be((10, false));
    }

    /// <summary>With the floor at 0 the export shows the motion's own pace, as the server then hits</summary>
    [Fact]
    public async Task WithTheFloorAtZero_TheExportShowsTheMotionsPaceAsync()
    {
        Fill();
        _floorMs = 0;
        var wolf = (await BuildAsync())["monsters"].Single(m => m.GetProperty("id").GetUInt32() == 101);
        wolf.GetProperty("attackSeconds").GetDouble().Should().Be(1.25); // a motion of 1.5 s at 120 %
    }

    /// <summary>As the server hits, walks and sees: its limits and its defaults are in the numbers, and what stands still has none of them.</summary>
    [Fact]
    public async Task HowAMonsterFightsIsWhatTheServerDoesAsync()
    {
        Fill();
        var monsters = (await BuildAsync())["monsters"].ToDictionary(m => m.GetProperty("id").GetUInt32());
        var wolf = monsters[101];
        // the realm's floor: 2 s at speed 120 is 1.67 s, over the motion of 1.5 s (which the speed does not scale)
        wolf.GetProperty("attackSeconds").GetDouble().Should().Be(1.67);
        wolf.GetProperty("movement").GetInt32().Should().Be(Entity.MONSTER_SPEED_LIMIT);
        wolf.GetProperty("reach").GetInt32().Should().Be(175);
        wolf.GetProperty("sight").GetInt32().Should().Be(SimpleBehaviour.SightOf(new MonsterData()));
        foreach (var still in new uint[] { 8001, 9001 })
            foreach (var field in new[] { "attackSeconds", "movement", "reach" }) monsters[still].TryGetProperty(field, out _).Should().BeFalse();
    }

    /// <summary>
    /// 10, 12 and 20 drop or are sold, 11 comes from upgrading 10 and 14 from 12. 13 needs 99, which only a monster nobody can meet has: neither goes out,
    /// nor does 11 say there is something after it.
    /// </summary>
    [Fact]
    public async Task ItemsAndSkillsNobodyCanGetStayInAsync()
    {
        Fill();
        static List<uint> Ids(IEnumerable<JsonElement> rows, string id = "id") => [.. rows.Select(r => r.GetProperty(id).GetUInt32())];
        var files = await BuildAsync();
        Ids(files["items"]).Should().Equal(10, 11, 12, 14, 20, 50, 28030, 28130);
        (_items, _skills).Should().Be((2, 2));
        files["items"].Should().OnlyContain(i => i.GetProperty("obtainable").GetBoolean());
        files["items"].Select(i => (i.GetProperty("upgradesTo").GetUInt32(), i.GetProperty("upgradeSet").GetInt32())).Take(4).Should().Equal((11, 1), (0, 0), (14, 3), (0, 0));
        Ids(files["upgrades"], "set").Should().Equal(1, 3);
        // a class skill, one with a book for sale and one that takes points; not the one whose book nobody has, nor the horse's
        Ids(files["skills"]).Should().BeEquivalentTo([(uint)ESkill.THREE_WAY_CUT, (uint)ESkill.COMBO, (uint)ESkill.MINING]);

        var all = await BuildAsync(all: true);
        (_items, _skills).Should().Be((0, 0));
        Ids(all["items"].Where(i => !i.GetProperty("obtainable").GetBoolean())).Should().Equal(13, 99);
        Ids(all["skills"].Where(s => !s.GetProperty("obtainable").GetBoolean())).Should().BeEquivalentTo([(uint)ESkill.LEADERSHIP, (uint)ESkill.HORSE_CHARGE]);
        Ids(all["upgrades"], "set").Should().Equal(1, 2, 3);
        // the monsters nobody can meet stay in with both
        Ids(all["monsters"]).Should().Equal(101, 8001, 9001);
    }

    /// <summary>
    /// 601 lives only in the dungeon and leaves an item. 602 is in noDrops, 603 comes in waves that drop nothing, 604 is the help of a boss: they are
    /// exported, but not what the table gives them. 605 gets up as 606, which is the one that drops. 607 is only in a dungeon that is off.
    /// </summary>
    [Fact]
    public async Task WhoLivesOnlyInADungeonIsExportedWithItsFloorsAsync()
    {
        Fill();
        static DungeonFile Read(string id, uint monster, string extra) => DungeonFile.Read(id + ".json", $$"""
            { "id": "{{id}}", "map": "secret_folder", "name": { "pt": "A Gruta", "en": "The Grotto" }, {{extra}}
              "entry": { "npc": 9001, "minLevel": 40, "maxLevel": 90, "minPlayers": 2, "maxPlayers": 8, "x": 711, "y": 712 },
              "exit": { "map": "secret_folder", "x": 713, "y": 714 }, "timeLimitSeconds": 1800,
              "phases": [
                { "at": { "x": 721, "y": 722 }, "spawn": [ { "monster": {{monster}}, "x": 731, "y": 732, "count": 3 }, { "monster": 602, "x": 733, "y": 734 }, { "monster": 605, "x": 735, "y": 736 } ],
                  "until": { "killed": "all" } },
                { "at": { "x": 741, "y": 742 }, "spawn": [ { "monster": 601, "x": 743, "y": 744 } ], "waves": { "spawn": [ { "monster": 603, "x": 745, "y": 746, "count": 4 } ], "everySeconds": 20, "maxAlive": 8 },
                  "thresholds": [ { "belowPercent": 50, "monster": 604, "count": 2 } ], "until": { "killed": 601 }, "limitSeconds": 600 },
                { "at": { "x": 751, "y": 752 }, "trueOne": { "monster": 601, "places": [ { "x": 1, "y": 1 }, { "x": 2, "y": 2 }, { "x": 3, "y": 3 } ] }, "until": { "killed": "true" } },
                { "at": { "x": 761, "y": 762 }, "spawn": [ { "monster": 601, "x": 1, "y": 1 } ], "objects": [ { "npc": 9001, "x": 2, "y": 2 } ],
                  "keys": [ { "item": 13, "from": [601], "everyKills": [1, 1] }, { "item": 14, "from": [601], "everyKills": [1, 1], "false": true } ], "until": { "used": { "item": 13, "on": 9001 } } } ] }
            """, new DungeonLimits(), new ContentReport())!;

        (uint Monster, uint Item)[] table = [(601, 13), (602, 99), (603, 99), (604, 99), (605, 99), (606, 28030), (607, 99)];
        await File.AppendAllTextAsync(Path.Combine(Data, "mob_drop_item.txt"), string.Concat(table.Select(t => $"Group\td{t.Monster}\n{{\n\ttype\tdrop\n\tmob\t{t.Monster}\n\t1\t{t.Item}\t1\t10\n}}\n")), TestContext.Current.CancellationToken);

        var files = await BuildAsync(dungeons: new[] { Read("cave", 601, """ "noDrops": [602], "rises": { "605": 606 }, """), Read("shut", 607, """ "enabled": false, """) }
            .Where(d => d.Enabled).ToArray());

        var dungeon = files["dungeons"].Single();
        dungeon.GetProperty("name").ToString().Should().Be("""{"pt":"A Gruta","en":"The Grotto"}""");
        foreach (var (field, value) in new[] { ("minLevel", 40), ("maxLevel", 90), ("minPlayers", 2), ("maxPlayers", 8), ("timeLimitSeconds", 1800), ("floors", 4) })
            dungeon.GetProperty(field).GetInt32().Should().Be(value, field);
        var steps = dungeon.GetProperty("steps").EnumerateArray().ToList();
        // the true one among three is not told apart, nor is the true key
        steps[2].GetProperty("goal").ToString().Should().Be("""{"kind":"findTheTrueOne","monsters":[601]}""");
        steps[2].GetProperty("monsters").ToString().Should().Be("""[{"monster":601,"count":3,"from":"start"}]""");
        steps[3].GetProperty("goal").ToString().Should().Be("""{"kind":"use","monsters":[9001]}""");
        var last = steps[1];
        (last.GetProperty("floor").GetInt32(), last.GetProperty("limitSeconds").GetInt32()).Should().Be((2, 600));
        last.GetProperty("goal").ToString().Should().Be("""{"kind":"kill","monsters":[601]}""");
        last.GetProperty("monsters").EnumerateArray().Select(m => (m.GetProperty("monster").GetUInt32(), m.GetProperty("from").GetString()))
            .Should().Equal((601, "start"), (603, "wave"), (604, "threshold"));

        var monsters = files["monsters"].ToDictionary(m => m.GetProperty("id").GetUInt32());
        monsters.Keys.Should().Contain([601u, 602u, 603u, 604u, 605u, 606u]).And.NotContain(607);
        monsters[601].GetProperty("dungeons").ToString().Should().Be("""[{"dungeon":"cave","floor":1},{"dungeon":"cave","floor":2},{"dungeon":"cave","floor":3},{"dungeon":"cave","floor":4}]""");
        monsters[101].TryGetProperty("dungeons", out _).Should().BeFalse();
        var dropping = files["drops"].Where(d => d.TryGetProperty("monster", out _)).Select(d => d.GetProperty("monster").GetUInt32()).Distinct();
        dropping.Where(m => m is > 600 and < 700).Should().BeEquivalentTo([601u, 606u]);
        files["items"].Select(i => i.GetProperty("id").GetUInt32()).Should().Contain(13).And.NotContain(99);
        foreach (var coordinate in new[] { "711", "721", "731", "741", "secret_folder" }) dungeon.ToString().Should().NotContain(coordinate);
    }

    /// <summary>The drop lines of a quest, with the written percent: the wolf and the one that counts as the wolf, not one that nobody can meet.</summary>
    [Fact]
    public async Task WhatAQuestDropsIsExportedWithItsQuestAsync()
    {
        Fill();
        var faults = new ContentReport();
        var quest = QuestDefinition.Read("flowers.quest", """
            // Flowers for the seller.
            quest flowers "Flores" | "Flowers"
            npc seller = 9001
            monster wolf = 101
            monster unmet = 500
            item flower = 13
            counter "Flores" | "Blossoms"
            start {
                from seller
                level 4
                offer {
                    seller: "Traz flores." | "Bring flowers."
                }
            }
            step gather {
                goal n: bring 5 flower to seller "Flores" | "Blossoms"
                drop flower from wolf, unmet 20% up to 5
                letter "Leva flores." | "Bring flowers."
                on talk seller {
                    finish {
                        experience 1
                    }
                }
            }
            """u8.ToArray(), faults);
        quest.Should().NotBeNull(faults.ToText());

        var files = await BuildAsync(quests: [quest!]);

        files["questDrops"].Single().ToString().Should().Be("""{"quest":"flowers","name":{"pt":"Flores","en":"Flowers"},"rule":"quest","item":13,"percent":20,"max":5,"monsters":[101],"tradeable":false}""");
        files["items"].Select(i => i.GetProperty("id").GetUInt32()).Should().Contain(13);
    }

    [Fact]
    public async Task ADropOfASeasonSaysNoNameOfThePeriodAsync()
    {
        Fill();
        var faults = new ContentReport();
        var quest = QuestDefinition.Read("eggs.quest", """
            // Eggs for the seller.
            quest eggs "Ovos" | "Eggs"
            npc seller = 9001
            monster wolf = 101
            item egg = 13
            period feast = "secret_feast"
            counter "Ovos" | "Eggs"
            start {
                from seller
                level 4
                offer {
                    seller: "Traz ovos." | "Bring eggs."
                }
            }
            step gather {
                goal n: bring 5 egg to seller "Ovos" | "Eggs"
                drop egg from wolf 20% up to 5 during feast
                letter "Leva ovos." | "Bring eggs."
                on talk seller {
                    finish {
                        experience 1
                    }
                }
            }
            """u8.ToArray(), faults);
        quest.Should().NotBeNull(faults.ToText());

        var row = (await BuildAsync(quests: [quest!]))["questDrops"].Single();

        row.GetProperty("seasonal").GetBoolean().Should().BeTrue();
        row.ToString().Should().NotContain("feast");
    }

    /// <summary>A boss has one point: the map and the time are enough. The seller, who also has one, is easy to find on purpose.</summary>
    [Fact]
    public async Task AMonsterWithASinglePlaceHasNoAreaAsync()
    {
        Fill();
        var places = (await BuildAsync())["places"].ToDictionary(p => p.GetProperty("monster").GetUInt32(), p => (Areas: p.GetProperty("areas").GetArrayLength(), Respawn: p.GetProperty("respawnMin").GetInt32()));
        places[8001].Should().Be((0, 3600));
        places[9001].Areas.Should().Be(1);
    }

    /// <summary>The map is 768 cells wide and 76800 units, so a cell of the grid is 1536 units. Only when asked for, and without the single place of a metin.</summary>
    [Fact]
    public async Task SpotsAreWholeCellsOfTheGridAsync()
    {
        Fill();
        (await BuildAsync()).Should().NotContainKey("spots");
        // the group of 10,11 touches the first cell; the wolf of 384,385 four; the seller is one point, and gets a whole cell
        (await BuildAsync(spots: true))["spots"].Select(s => s.ToString()).Should().Equal(
            """{"map":7,"left":0,"top":0,"width":1536,"height":3072,"respawnMin":30,"respawnMax":30,"monsters":[{"monster":101,"count":1.5}]}""",
            """{"map":7,"left":69120,"top":0,"width":1536,"height":1536,"respawnMin":1,"respawnMax":1,"monsters":[{"monster":9001,"count":1}]}""",
            """{"map":7,"left":36864,"top":36864,"width":3072,"height":3072,"respawnMin":90,"respawnMax":90,"monsters":[{"monster":101,"count":1}]}""");
    }

    /// <summary>Spawns on the same cells are one row, and nothing is off the grid or outside the map, whatever the file says.</summary>
    [Fact]
    public async Task NoPointCanBeReadBackFromTheSpotsAsync()
    {
        Fill();
        // all over the map and past its edges, with every kind of range
        Write("maps/secret_folder/regen.txt", string.Concat(Enumerable.Range(0, 400).Select(n =>
            $"m\t{n * 37 % 820 - 20}\t{n * 91 % 820 - 20}\t{n % 3 * 9}\t{n % 40}\t0\t0\t{n % 90 + 1}s\t100\t1\t101\n")) +
            "m\t20\t20\t2\t2\t0\t0\t30s\t100\t1\t101\nm\t21\t22\t1\t3\t0\t0\t95s\t100\t1\t101\n");
        var spots = (await BuildAsync(spots: true))["spots"].Where(s => s.GetProperty("monsters")[0].GetProperty("monster").GetUInt32() == 101)
            .Select(s => (Left: Of(s, "left"), Top: Of(s, "top"), Width: Of(s, "width"), Height: Of(s, "height"), Longest: Of(s, "respawnMax"), Count: s.GetProperty("monsters")[0].GetProperty("count").GetDouble())).ToList();
        spots.Should().OnlyContain(s => s.Left % 1536 == 0 && s.Top % 1536 == 0 && s.Width % 1536 == 0 && s.Height % 1536 == 0);
        spots.Should().OnlyContain(s => s.Left >= 0 && s.Top >= 0 && s.Width > 0 && s.Height > 0 && s.Left + s.Width <= 76800 && s.Top + s.Height <= 76800);
        spots.Select(s => (s.Left, s.Top, s.Width, s.Height)).Should().OnlyHaveUniqueItems();
        spots.Sum(s => s.Count).Should().Be(402);
        var joined = spots.Single(s => (s.Left, s.Top, s.Width, s.Height) == (1536, 1536, 1536, 1536));
        joined.Count.Should().BeGreaterThanOrEqualTo(2);
        joined.Longest.Should().Be(95);

        static int Of(JsonElement spot, string name) => spot.GetProperty(name).GetInt32();
    }

    /// <summary>
    /// A boss with two points on the same cells has a single place too, its guards would give it away, and what then only one place has goes with them.
    /// </summary>
    [Fact]
    public async Task ABossAndItsGuardsHaveNoSpotAsync()
    {
        Fill();
        File.Delete(Path.Combine(Data, "maps/secret_folder/stone.txt"));
        Write("group.txt", "Group\ta\n{\n\tLeader\tx\t8001\n\tVnum\t50\n\t1\tx\t102\n\t2\tx\t101\n}\n");
        // the boss with its guards twice on the same cells; a guard elsewhere, now alone; the wolves are in two more places
        Write("maps/secret_folder/regen.txt", "g\t100\t100\t1\t1\t0\t0\t30s\t100\t1\t50\ng\t101\t101\t1\t1\t0\t0\t30s\t100\t1\t50\nm\t300\t300\t0\t0\t0\t0\t30s\t100\t1\t102\n" +
            "m\t500\t500\t0\t0\t0\t0\t30s\t100\t1\t101\nm\t600\t600\t0\t0\t0\t0\t30s\t100\t1\t101\n");
        var spots = (await BuildAsync(spots: true))["spots"].Where(s => s.GetProperty("monsters")[0].GetProperty("monster").GetUInt32() != 9001).ToList();
        spots.Select(s => (s.GetProperty("left").GetInt32() / 1536, s.GetProperty("monsters").ToString())).Should().Equal((32, """[{"monster":101,"count":1}]"""), (39, """[{"monster":101,"count":1}]"""));
    }

    /// <summary>The chances of the export are the ones the game draws: a draw of the group for every number there is.</summary>
    [Fact]
    public void TheShareOfAnItemIsTheOneOfTheDraws()
    {
        var group = new MonsterItemGroup { MonsterProtoId = 1, MinKillCount = 4 };
        foreach (var weight in new uint[] { 30, 10, 60 }) group.AddDrop(weight, 1, weight, 0);
        var random = Substitute.For<Random>();
        var drawn = new int[3];
        for (var n = 1; n <= 100; n++)
        {
#pragma warning disable CA5394 // it is told what to give
            random.Next(1, 101).Returns(n);
#pragma warning restore CA5394
            drawn[group.GetOneIndex(random)]++;
        }

        drawn.Select(d => d / 100.0).Should().Equal(group.ShareOf(0), group.ShareOf(1), group.ShareOf(2));
        DropProvider.KillGroupChance(4, DropProvider.Delta(100, 100)).Should().Be(DropProvider.DropRange / 4);
        DropProvider.MetinChance(60, DropProvider.Delta(100, 100)).Should().Be(DropProvider.DropRange / 100 * 60);
    }

    /// <summary>Publishing the output folder must not take the settings of the server with it, not even through a link.</summary>
    [Fact]
    public async Task TheOutputCannotTouchTheServersFolderAsync()
    {
        var link = _output + "-link";
        if (OperatingSystem.IsWindows())
        {
            // a junction needs no rights, unlike a symbolic link
            using var made = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", ["/c", "mklink", "/J", link, _server]) { RedirectStandardOutput = true })!;
            await made.WaitForExitAsync(TestContext.Current.CancellationToken);
        }
        else Directory.CreateSymbolicLink(link, _server);

        try
        {
            string[] refused = [_server, _server.ToUpperInvariant(), _server + Path.DirectorySeparatorChar, Path.Combine(_server, "out"), Path.Combine(_server, "data", "..", "x"), Path.GetDirectoryName(_server)!, link, Path.Combine(link, "out")];
            foreach (var folder in refused)
            {
                using var error = new StringWriter();
                (await Program.RunAsync([_server, folder], TextWriter.Null, error)).Should().Be(2, folder);
                error.ToString().Should().Contain("cannot be the server's folder");
            }

            Program.Overlap(_server, _server + "-2").Should().BeFalse(); // a neighbour with the same start
            Directory.GetFileSystemEntries(_server).Should().ContainSingle(); // the data, and nothing was created
        }
        finally
        {
            Directory.Delete(link);
        }
    }

    /// <summary>One line and the exit code of a server with wrong data, not a stack trace.</summary>
    [Fact]
    public async Task WrongDataEndsWithOneLineAsync()
    {
        Fill();
        Write("exp.csv", "300\nmany\n");
        using var error = new StringWriter();
        (await Program.RunAsync([_server, _output], TextWriter.Null, error)).Should().Be(FatalLoadException.ExitCode);
        error.ToString().TrimEnd().Split('\n')[^1].Should().Contain("line 2").And.NotContain(" at ");
        Directory.Exists(_output).Should().BeFalse();
    }

    [Fact]
    public async Task AClosedMapStaysOutAndAQuestThatCannotRunIsAnErrorAsync()
    {
        Fill();
        File.Copy(Path.Combine("Fixtures", "item_proto"), Path.Combine(Data, "item_proto"));
        File.Copy(Path.Combine("Fixtures", "mob_proto"), Path.Combine(Data, "mob_proto"));
        Write("atlasinfo.txt", "secret_folder\t0\t0\t3\t3\n");
        Write("maps/index", "7 secret_folder\n");
        Directory.CreateDirectory(Path.Combine(Data, "quests"));
        Write("quests/broken.quest", "quest broken\n");
        await File.WriteAllTextAsync(Path.Combine(_server, "appsettings.json"), """{"maps":["secret_folder"],"Game":{"Maps":{"Closed":["secret_folder"]}}}""", TestContext.Current.CancellationToken);
        using var error = new StringWriter();

        (await Program.RunAsync([_server, _output], TextWriter.Null, error)).Should().Be(0, error.ToString());

        (await File.ReadAllTextAsync(Path.Combine(_output, "maps.json"), TestContext.Current.CancellationToken)).Should().Be("[]\n");
        error.ToString().Should().Contain("Error: quests/broken.quest").And.NotContain("Warning: quests/");
    }

    /// <summary>The command from end to end, with the one-entry protos of the other tests.</summary>
    [Fact]
    public async Task TheCommandWritesTheSameBytesTwiceAndNoSecretAsync()
    {
        Fill();
        File.Copy(Path.Combine("Fixtures", "item_proto"), Path.Combine(Data, "item_proto"));
        File.Copy(Path.Combine("Fixtures", "mob_proto"), Path.Combine(Data, "mob_proto"));
        Write("atlasinfo.txt", "secret_folder\t0\t0\t3\t3\nother_folder\t76800\t0\t3\t3\n");
        Write("maps/index", "7 secret_folder\n");
        Directory.CreateDirectory(Path.Combine(Data, "dungeons"));
        Write("dungeons/cave.json", """
            { "id": "cave", "map": "secret_folder", "entry": { "npc": 9001, "minLevel": 40, "maxLevel": 90, "minPlayers": 1, "maxPlayers": 8, "x": 7321, "y": 7322 },
              "exit": { "map": "secret_folder", "x": 7323, "y": 7324 }, "timeLimitSeconds": 1800 }
            """);
        Directory.CreateDirectory(Path.Combine(Data, "quests"));
        Write("quests/hello.quest", """
            // The dog carries it.
            quest hello "Olá" | "Hello"
            npc man = 101
            monster dog = 101
            item thing = 10
            counter "Coisas" | "Things"
            start {
                from man
                level 4
                offer {
                    man: "Traz." | "Bring."
                }
            }
            step gather {
                goal n: bring 1 thing to man "Coisas" | "Things"
                drop thing from dog 30% up to 1
                letter "Leva." | "Bring."
                on talk man {
                    finish {
                        experience 1
                    }
                }
            }
            """);
        // a dungeon that is off, and places with numbers that nothing else has
        Write("dungeons/hidden_cellar.json", """
            { "id": "hidden_cellar", "enabled": false, "map": "secret_folder", "entry": { "npc": 101, "minLevel": 1, "maxLevel": 2, "minPlayers": 1, "maxPlayers": 1, "x": 7311, "y": 7312 },
              "exit": { "map": "secret_folder", "x": 7313, "y": 7314 }, "timeLimitSeconds": 60 }
            """);
        // a chance below one unit of the server's draw
        Write("common_drop_item.txt", "PAWN\n1\t15\t0.000001\t10\t1000\n");
        await File.WriteAllTextAsync(Path.Combine(_server, "appsettings.json"),
            """{"maps":["secret_folder","other_folder"],"Database":{"ConnectionString":"Pwd=hidden"},"Auth":{"StaffGroup":"Operator"},"Game":{"Rates":{"Exp":[{"From":1,"Rate":250}]}}}""", TestContext.Current.CancellationToken);
        var target = Directory.CreateDirectory(_output).FullName;
        // from an older run and from somebody else: ours goes, the other stays
        await File.WriteAllTextAsync(Path.Combine(target, "shops.json"), "old", TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(Path.Combine(target, "notes.txt"), "mine", TestContext.Current.CancellationToken);
        using var error = new StringWriter();
        using var said = new StringWriter();
        (await Program.RunAsync([_server, target], said, error)).Should().Be(0, error.ToString());
        error.ToString().Should().Contain("other_folder"); // only the person who runs it is told
        var first = Read();
        first.Keys.Should().BeEquivalentTo("items", "monsters", "skills", "maps", "places", "drops", "shops", "brewing", "upgrades", "scrolls", "bonuses", "rules", "questDrops", "dungeons", "export", "notes");
        first["shops"].Should().NotContain("old");
        first["notes"].Should().Be("mine");
        (await Program.RunAsync([_server, target], TextWriter.Null, TextWriter.Null)).Should().Be(0);
        Read().Where(f => f.Key != "export").Should().BeEquivalentTo(first.Where(f => f.Key != "export"));
        (await Program.RunAsync([_server, target, "--include-spots"], TextWriter.Null, TextWriter.Null)).Should().Be(0);
        Read()["export"].Should().Contain("\"spots\":");
        // without them again, the file of that run goes away
        (await Program.RunAsync([_server, target], TextWriter.Null, TextWriter.Null)).Should().Be(0);
        Read().Should().NotContainKey("spots");
        first["dungeons"].Should().Contain("\"id\":\"cave\"");
        first["questDrops"].Should().Contain("\"quest\":\"hello\"").And.Contain("\"percent\":30");
        first["export"].Should().Contain("\"zeroChanceDrops\":1");
        said.ToString().Should().Contain("1 drops have a chance of 0");
        first["export"].Should().Contain("\"format\":1").And.Contain("\"monsters\":1").And.Contain("\"includesUnobtainable\":false");
        string.Concat(first.Values).Should().NotContainAny("secret_folder", "other_folder", "hidden", "Operator", "7311", "7312", "7313", "7314", "7321", "7322", "7323", "7324", Environment.UserName, "wiki-export-");

        (await Program.RunAsync([], TextWriter.Null, TextWriter.Null)).Should().Be(2);

        Dictionary<string, string> Read() => Directory.GetFiles(target).ToDictionary(f => Path.GetFileNameWithoutExtension(f)!, File.ReadAllText);
    }
}
