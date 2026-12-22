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
using Pallasite.Game.Drops;
using Pallasite.Game.Extensions;
using Pallasite.Game.PlayerUtils;
using Pallasite.Game.Services;
using Pallasite.Game.Shops;
using Pallasite.WikiExportTool;

namespace Game.Tests;

/// <summary>The export for a wiki, with made-up data: the numbers are the server's and what players must not see stays in.</summary>
public sealed class WikiExportTests : IDisposable
{
    private readonly string _server = Directory.CreateTempSubdirectory("wiki-export-").FullName;
    private string Data => Path.Combine(_server, "data");

    public WikiExportTests() => Directory.CreateDirectory(Path.Combine(Data, "maps", "secret_folder"));

    public void Dispose() => Directory.Delete(_server, recursive: true);

    private void Write(string file, string text) => File.WriteAllText(Path.Combine(Data, file), text);

    private static ItemData Item(uint id, uint upgrade = 0, ushort set = 0) => new()
    {
        Id = id, Name = "internal" + id, TranslatedName = "Item " + id, Size = 1, BuyPrice = 100, SellPrice = 50, UpgradeId = upgrade, UpgradeSet = set,
        AntiFlags = (uint)(EAntiFlags.SHAMAN | EAntiFlags.GIVE), WearFlags = (uint)EWearFlags.WEAPON,
        Limits = [new ItemLimitData { Type = (byte)ELimitType.LEVEL, Value = 30 }, new ItemLimitData()],
        Applies = [new ItemApplyData { Type = (byte)EApplyType.STR, Value = unchecked((uint)-3) }, new ItemApplyData()], Values = [0, 1, 2, 3, 4, 5]
    };

    private static MonsterData Monster(uint id, EEntityType type = EEntityType.MONSTER, uint dropItem = 0) => new()
    {
        Id = id, Name = "internal" + id, TranslatedName = "Monster " + id, Folder = "model_folder", Type = type, Rank = (byte)EMonsterLevel.KNIGHT, Level = 20,
        Hp = 1000, MinGold = 10, MaxGold = 20, DamageRange = [5, 9], BattleType = EBattleType.MELEE, AiFlag = EAiFlags.AGGRESSIVE, RaceFlag = (uint)ERaceFlags.ORC, ImmuneFlag = 1 | 4,
        Resists = [10, 0, 0, 236, 0, 0, 0, 0, 0, 0, 0], DropItemId = dropItem
    };

    private async Task<Dictionary<string, List<JsonElement>>> BuildAsync(int itemRate = 100, int yangRate = 100)
    {
        var token = TestContext.Current.CancellationToken;
        using var files = new PhysicalFileProvider(Data);
        ItemData[] items = [Item(10, 11, 1), Item(11, 12, 1), Item(12), Item(20), Item(28030), Item(28130), Item(99)];
        var manager = Substitute.For<IItemManager>();
        manager.GetItem(Arg.Any<uint>()).Returns(c => items.FirstOrDefault(i => i.Id == c.Arg<uint>()));
        var options = new GameOptions { Drops = { MetinStones = [new MetinStoneDrop(8001, 50, [60, 40])], SpiritStones = [28030] }, Rates = { Exp = [new() { From = 1, Rate = 250 }], Item = itemRate, GoldAmount = yangRate, GoldDrop = yangRate } };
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
        var source = new WikiSource(manager, items,
            [Monster(101, dropItem: 20), Monster(102), Monster(8001, EEntityType.STONE), Monster(9001, EEntityType.NPC), Monster(500), Monster(10001, EEntityType.WARP)], [], drops, refine, bonuses, shops, experience,
            [new WikiMap(7, 3, 3, await new SpawnPointProvider(NullLogger<SpawnPointProvider>.Instance, parser, files).GetSpawnPointsForMapAsync("secret_folder"))],
            (await groups.GetSpawnGroupsAsync()).ToDictionary(g => g.Id), (await groups.GetSpawnGroupCollectionsAsync()).ToDictionary(g => g.Id), options);
        return WikiExport.Build(source).ToDictionary(f => f.File, f => f.Rows.Select(r => JsonSerializer.SerializeToElement(r, r.GetType(), Program.Json)).ToList());
    }

    private void Fill()
    {
        // two groups with the same chance, one of them with two wolves; one alone in the centre; a metin; the seller
        Write("maps/secret_folder/regen.txt", "r\t10\t11\t5\t5\t0\t0\t30s\t100\t1\t900\nm\t384\t385\t5\t5\t0\t0\t90s\t100\t1\t101\n");
        Write("maps/secret_folder/stone.txt", "m\t700\t701\t5\t5\t0\t0\t1h\t100\t1\t8001\n");
        Write("maps/secret_folder/npc.txt", "m\t702\t13\t0\t0\t0\t1\t0s\t100\t1\t9001\nm\t5\t5\t0\t0\t0\t1\t0s\t100\t1\t10001\n");
        Write("group.txt", "Group\ta\n{\n\tLeader\tx\t101\n\tVnum\t50\n\t1\tx\t101\n}\nGroup\tb\n{\n\tLeader\tx\t101\n\tVnum\t51\n}\n");
        Write("group_group.txt", "Group\tc\n{\n\tVnum\t900\n\t1\t50\t1\n\t2\t51\t1\n}\n");
        Write("mob_drop_item.txt",
            "Group\ta\n{\n\ttype\tdrop\n\tmob\t101\n\t1\t10\t1\t10\n}\nGroup\tb\n{\n\ttype\tkill\n\tmob\t101\n\tkill_drop\t4\n\t1\t20\t1\t30\t0\n\t2\t12\t1\t10\t0\n}\n" +
            "Group\tc\n{\n\ttype\tlimit\n\tmob\t101\n\tlevel_limit\t25\n\t1\t20\t2\t50\n}\nGroup\td\n{\n\ttype\tdrop\n\tmob\t500\n\t1\t99\t1\t100\n}\n");
        Write("common_drop_item.txt", "PAWN\n1\t15\t0.08\t10\t1000\n");
        Write("shops.tsv", "vnum\tname\tnpc_vnum\n1\tseller\t9001\n2\tnobody\t9999\n");
        Write("shop_items.tsv", "shop_vnum\titem_vnum\tcount\n1\t20\t5\n2\t99\t1\n");
        Write("refine_proto.txt", "1 5000 60 20 2\n");
        Write("refine_scrolls.txt", "20 blessing\n");
        Write("item_attr.txt", "STR 3 2 4 6 8 12 5 0 0 0 0 0 4 0\n");
        Write("exp.csv", "300\n800\n");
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
        files["shops"].Should().ContainSingle().Which.ToString().Should().Be("""{"npc":9001,"items":[{"item":20,"count":5,"price":500}]}""");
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
        // 10 drops, 11 and 12 come from upgrading it; 99 only from a monster nobody can meet
        files["items"].Where(i => i.GetProperty("obtainable").GetBoolean()).Select(i => i.GetProperty("id").GetUInt32()).Should().Equal(10, 11, 12, 20, 28030, 28130);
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

    /// <summary>The command from end to end, with the one-entry protos of the other tests.</summary>
    [Fact]
    public async Task TheCommandWritesTheSameBytesTwiceAndNoSecretAsync()
    {
        Fill();
        File.Copy(Path.Combine("Fixtures", "item_proto"), Path.Combine(Data, "item_proto"));
        File.Copy(Path.Combine("Fixtures", "mob_proto"), Path.Combine(Data, "mob_proto"));
        Write("atlasinfo.txt", "secret_folder\t0\t0\t3\t3\nother_folder\t76800\t0\t3\t3\n");
        Write("maps/index", "7 secret_folder\n");
        await File.WriteAllTextAsync(Path.Combine(_server, "appsettings.json"),
            """{"maps":["secret_folder","other_folder"],"Database":{"ConnectionString":"Pwd=hidden"},"Game":{"Rates":{"Exp":[{"From":1,"Rate":250}]}}}""", TestContext.Current.CancellationToken);
        var target = Path.Combine(_server, "out");
        using var error = new StringWriter();
        (await Program.RunAsync([_server, target], TextWriter.Null, error)).Should().Be(0, error.ToString());
        error.ToString().Should().Contain("other_folder"); // only the person who runs it is told
        var first = Read();
        first.Keys.Should().BeEquivalentTo("items", "monsters", "skills", "maps", "places", "drops", "shops", "upgrades", "scrolls", "bonuses", "rules", "export");
        (await Program.RunAsync([_server, target], TextWriter.Null, TextWriter.Null)).Should().Be(0);
        Read().Where(f => f.Key != "export").Should().BeEquivalentTo(first.Where(f => f.Key != "export"));
        first["export"].Should().Contain("\"format\":1").And.Contain("\"monsters\":1");
        string.Concat(first.Values).Should().NotContainAny("secret_folder", "other_folder", "hidden", Environment.UserName, "wiki-export-");

        (await Program.RunAsync([], TextWriter.Null, TextWriter.Null)).Should().Be(2);

        Dictionary<string, string> Read() => Directory.GetFiles(target).ToDictionary(f => Path.GetFileNameWithoutExtension(f)!, File.ReadAllText);
    }
}
