using System.Diagnostics;
using AwesomeAssertions;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Monsters;
using Pallasite.Game;
using Pallasite.Game.Drops;
using Pallasite.Game.Extensions;
using Pallasite.Game.PartyFinding;
using Pallasite.Game.Services;

namespace Game.Tests;

/// <summary>The drops tab of the party finder, server side (PF-05, bosses only): the number is the one the kill draws against, at the level of who asks</summary>
public sealed class PartyFinderDropsTests
{
    private const uint Mob = 691;
    private readonly PartyFinderOptions _options = new() { Enabled = true };
    private readonly GameOptions _game = new();
    private readonly IDropProvider _provider = Substitute.For<IDropProvider>();
    private readonly Dictionary<uint, ItemData> _items = [];
    private readonly PartyFinder _finder;
    private Func<uint, byte, IEnumerable<DropRow>>? _rows;
    private Func<string, byte, IEnumerable<DropRow>>? _dungeonRows;
    private static readonly FinderTarget Boss = new(0, TargetKind.Boss, "map_a", "map_a", Mob, "Boss", 40, 0, 0, 1, 8, 600, 600);
    private static readonly FinderTarget Dungeon = new(1, TargetKind.Dungeon, "dg_a", "map_b", 0, "Dungeon", 0, 30, 40, 2, 4, 0, 0);

    public PartyFinderDropsTests()
    {
        var data = new MonsterData { Id = Mob, Type = EEntityType.MONSTER, Rank = (byte)EMonsterLevel.BOSS, Level = 40 };
        _provider.EtcDrops.Returns([]);
        _provider.LevelDrops.Returns([]);
        var host = new FinderHost
        {
            Find = _ => null, EnemiesOf = _ => [], Admit = (_, _) => PartyJoinError.None, Targets = () => [Boss, Dungeon], Tell = (_, _) => { },
            Drops = (monster, level) => _rows?.Invoke(monster, level) ?? DropChances.Rows(_provider, _game, data, level),
            DungeonDrops = (id, level) => _dungeonRows?.Invoke(id, level) ?? [],
            Item = id => _items.GetValueOrDefault(id),
        };
        _finder = new PartyFinder(new FakeTimeProvider(), new PartyManager(new FakeTimeProvider()), host, _options);
        _finder.Load();
    }

    private static FinderPlayer At(byte level, byte playerClass = 0) =>
        new(1, Guid.NewGuid(), "P", playerClass, level, EEmpire.CHUNJO, null, true, false, false, false, null);

    private FinderDrops Drops(byte level, byte playerClass = 0) => _finder.DropsOf(At(level, playerClass), 0).Drops!;

    private void SetUpTables()
    {
        _provider.GetDropItemsGroupForMob(Mob).Returns(new DropItemGroup { MonsterProtoId = Mob, Drops = [new() { ItemProtoId = 10, Amount = 1, Chance = 10_000 }] });
        _provider.GetMonsterDropsForMob(Mob).Returns(new MonsterItemGroup { MonsterProtoId = Mob, MinKillCount = 100, Drops = [new() { ItemProtoId = 11, Amount = 2 }], Probabilities = [1] });
        _provider.LevelDrops.Returns([new LevelItemGroup { MonsterProtoId = Mob, LevelLimit = 25, Drops = [new() { ItemProtoId = 12, Amount = 1, Chance = 10_000 }] }]);
    }

    [Theory]
    [InlineData(30, 375_000u, 1_500_000u)] // a boss with the player 10 levels below: 150 %
    [InlineData(40, 250_000u, 1_000_000u)]
    [InlineData(50, 75_000u, 300_000u)] // 10 levels above: the table of the bosses, 30 %
    public void TheChanceIsTheOneOfTheKill_AtTheLevelOfWhoAsks(byte level, uint single, uint killGroup)
    {
        SetUpTables();
        var rows = Drops(level).Parts.Single().ToDictionary(r => r.Item);
        rows[10].Should().Be(new FinderDropRow(Mob, 10, 1, single, 0, 0));
        rows[11].Should().Be(new FinderDropRow(Mob, 11, 2, killGroup, 1, 0)); // one of these
        rows[12].Should().Be(new FinderDropRow(Mob, 12, 1, 1_000_000, 2, 25)); // from level 25: no level changes the chance
        Drops(level).Level.Should().Be(level);
    }

    [Fact]
    public void ANewLevel_ChangesTheNumber()
    {
        SetUpTables();
        Drops(40).Parts.Single().Single(r => r.Item == 10).Chance.Should().Be(250_000u);
        Drops(30).Parts.Single().Single(r => r.Item == 10).Chance.Should().Be(375_000u);
    }

    [Fact]
    public void TheRateOfTheServer_IsInTheNumber()
    {
        SetUpTables();
        _game.Rates.Item = 200;
        Drops(40).Parts.Single().Single(r => r.Item == 10).Chance.Should().Be(500_000u);
    }

    [Fact]
    public void TheLastOnesAreKeptReady_AtMostSixtyFour_AndTheSameAnswerComesBack()
    {
        SetUpTables();
        var first = Drops(40);
        Drops(40).Should().BeSameAs(first);
        Drops(40, playerClass: 1).Should().NotBeSameAs(first); // another class orders them in its own way
        _finder.DropsWorkedOut.Should().Be(2);
        for (byte level = 1; level <= 70; level++) Drops(level);
        _finder.DropsWorkedOut.Should().BeLessThan(2 + 70 + 1);
        Drops(70).Should().BeSameAs(Drops(70));
    }

    [Fact]
    public void TheRows_AreWhatTheClassCanUseFirst_ThenByTypeAndChance()
    {
        _provider.GetDropItemsGroupForMob(Mob).Returns(new DropItemGroup
        {
            MonsterProtoId = Mob,
            Drops = [new() { ItemProtoId = 20, Amount = 1, Chance = 90_000 }, new() { ItemProtoId = 21, Amount = 1, Chance = 10_000 },
                     new() { ItemProtoId = 22, Amount = 1, Chance = 50_000 }, new() { ItemProtoId = 23, Amount = 1, Chance = 20_000 }],
        });
        _items[20] = new ItemData { Id = 20, Type = 1, AntiFlags = (uint)EAntiFlags.WARRIOR }; // a warrior cannot use it
        _items[21] = new ItemData { Id = 21, Type = 1 };
        _items[22] = new ItemData { Id = 22, Type = 5 };
        _items[23] = new ItemData { Id = 23, Type = 1 };
        Drops(40, playerClass: 0).Parts.Single().Select(r => r.Item).Should().Equal(23u, 21u, 22u, 20u); // usable by type, the likelier first; then the rest
        Drops(40, playerClass: 1).Parts.Single().Select(r => r.Item).Should().Equal(20u, 23u, 21u, 22u); // a ninja can use it
    }

    [Fact]
    public void MoreRowsThanFit_AreCutFromTheEnd_InAtMostEightParts()
    {
        DropRow Row(uint item) => new(Mob, null, item, 1, 1, "each");
        _rows = (_, _) => Enumerable.Range(1, 201).Select(i => Row((uint)i));
        _finder.DropsOf(At(40), 0).Drops!.Parts.Select(p => p.Length).Should().Equal(200, 1);
        _rows = (_, _) => Enumerable.Range(1, 1_601).Select(i => Row((uint)i));
        var cut = _finder.DropsOf(At(41), 0).Drops!; // another level: the first is kept ready
        cut.Parts.Should().HaveCount(8).And.OnlyContain(p => p.Length == 200);
        cut.Cut.Should().Be(1);
        cut.Parts[^1][^1].Item.Should().Be(1_600u);
    }

    [Fact]
    public void ClosedAndNoTarget_AreAnsweredWithTheirCode()
    {
        _finder.DropsOf(At(40), 7).Code.Should().Be(FinderCode.NoTarget);
        _options.Enabled = false;
        _finder.DropsOf(At(40), 0).Code.Should().Be(FinderCode.Closed);
    }

    [Fact]
    public void ADungeonTarget_IsAnsweredFromItsRows_NotWithNoTarget_AndAnEmptyOneIsOneEmptyPart()
    {
        _finder.DropsOf(At(40), 1).Should().Match<(FinderCode Code, FinderDrops? Drops)>(r => r.Code == FinderCode.Ok && r.Drops!.Parts.Count == 0);
        _dungeonRows = (id, _) => id == "dg_a" ? [new DropRow(null, null, 500, 2, 25, "each"), new DropRow(42, null, 10, 1, 1.5, "each")] : [];

        var drops = _finder.DropsOf(At(35, 1), 1);

        drops.Code.Should().Be(FinderCode.Ok);
        drops.Drops!.Parts.Single().Select(r => (r.Monster, r.Item, r.Chance)).Should().Equal((0u, 500u, 25_000_000u), (42u, 10u, 1_500_000u));
    }

    private const string DungeonJson = """
        { "id": "cave", "map": "test_map",
          "entry": { "npc": 9000, "minLevel": 5, "maxLevel": 50, "minPlayers": 1, "maxPlayers": 4, "x": 500, "y": 500 },
          "exit": { "map": "test_map", "x": 600, "y": 600 }, "timeLimitSeconds": 600, "noDrops": [43],
          "prize": { "perDay": 1, "experience": 100, "items": [ { "item": 500, "count": 2, "oneIn": 4 } ] },
          "phases": [
            { "at": { "x": 500, "y": 500 }, "spawn": [ { "monster": 101, "x": 500, "y": 500 }, { "group": 7, "x": 500, "y": 500 } ], "until": { "killed": "all" } },
            { "at": { "x": 500, "y": 500 }, "spawn": [ { "monster": 88, "x": 500, "y": 500 } ], "until": { "killed": 88 },
              "thresholds": [ { "belowPercent": 50, "monster": 77, "count": 2 } ] },
            { "at": { "x": 500, "y": 500 }, "waves": { "spawn": [ { "monster": 55, "x": 500, "y": 500 } ], "everySeconds": 10, "maxAlive": 5 },
              "until": { "kills": [3, 5] } } ] }
        """;

    [Fact]
    public void TheRowsOfADungeon_AreItsPrize_ThenEachMonsterOfItsFileOnce_WithoutNoDropsAndWavesThatLeaveNothing()
    {
        var file = Pallasite.Game.Dungeons.DungeonFile.Parse("cave.json", DungeonJson);
        var group = new Pallasite.API.Game.World.SpawnGroup { Id = 7, Leader = 42, Members = [new() { Id = 43 }, new() { Id = 101 }] };

        var rows = FinderDungeonDrops.Rows(file, id => id == 7 ? group : null, m => [new DropRow(m, null, m + 1000, 1, 1, "each")]).ToList();

        rows.Select(r => (r.Monster, r.Item)).Should().Equal(((uint?)null, 500u), (101u, 1101u), (42u, 1042u), (88u, 1088u), (77u, 1077u));
        rows[0].Chance.Should().Be(25);
        rows[0].Count.Should().Be(2u);
    }

    [Fact]
    public void FiftyPlayersAsk_FromTheTablesInMemory_AndTheTimeIsMeasured()
    {
        SetUpTables();
        var clock = Stopwatch.StartNew();
        for (var i = 0; i < 50; i++) Drops((byte)(30 + i % 20));
        clock.Stop();
        clock.ElapsedMilliseconds.Should().BeLessThan(500); // measured, not a promise: see the report of PF-05
    }
}
