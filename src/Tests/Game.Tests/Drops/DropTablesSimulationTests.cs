using System.Globalization;
using AwesomeAssertions;
using Game.Tests.Extensions;
using Pallasite.Tests;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using Pallasite.API.Core.Timekeeping;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Combat;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.World;
using Pallasite.Extensions;
using Pallasite.Game;
using Pallasite.Game.Extensions;
using Pallasite.Game.Services;
using Pallasite.Game.World.Entities;

namespace Game.Tests;

/// <summary>
/// The count of what falls (BAL-09): monsters die by the server's own code, from the hit to the item on the ground, and
/// what fell is counted. With made-up tables always; with a real data folder when an operator asks for it.
/// </summary>
public sealed class DropTablesSimulationTests : IAsyncDisposable
{
    private const int Kills = 100_000;

    // a data folder with the files of tools/analysis/drop_tables.py, and where to write the count for its --counts
    private const string DataVariable = "DROP_TABLES_DATA", CountsVariable = "DROP_TABLES_COUNTS";

    private readonly ServiceProvider _services;
    private readonly Ground _map = new();
    private readonly List<PlayerEntity> _players = [];
    private DirectoryInfo? _temporary;

    public DropTablesSimulationTests()
    {
        System.Text.Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance);
        var experience = Substitute.For<IExperienceManager, ILoadable>(); // needs 0 for every level: nobody levels up on the way
        experience.MaxLevel.Returns((byte)120);
        _services = new ServiceCollection()
            .AddCoreServices(new ConfigurationBuilder().Build())
            .AddGameServices()
            .AddSingleton(Substitute.For<IServerBase>())
            .AddPallasiteTestLogger()
            .UseInMemoryCache()
            .AddSingleton(Substitute.For<IHostEnvironment>())
            .AddSingleton<IConfiguration>(_ => new ConfigurationBuilder().AddPallasiteDefaults()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    { "Database:Provider", "sqlite" }, { "Database:ConnectionString", "Data Source=drop_tables.db" }
                }).Build())
            .Replace(new ServiceDescriptor(typeof(IExperienceManager), _ => experience, ServiceLifetime.Singleton))
            .Replace(new ServiceDescriptor(typeof(IFileProvider), _ => Substitute.For<IFileProvider>(), ServiceLifetime.Singleton))
            .BuildServiceProvider();
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var player in _players) player.Dispose();
        await _services.DisposeDrainedAsync();
        _temporary?.Delete(recursive: true);
    }

    private PlayerEntity Player(byte level)
    {
        var player = ActivatorUtilities.CreateInstance<PlayerEntity>(_services,
            new PlayerData { Id = level, Name = "Hunter" + level, Level = level, Empire = EEmpire.CHUNJO }, new FakeConnection(_services.GetRequiredService<IServerBase>()));
        _players.Add(player);
        return player;
    }

    /// <summary>Kills the monster <paramref name="times"/> times with a player of its level; what fell, by item</summary>
    private Dictionary<uint, long> Kill(IMonsterManager monsters, IDropProvider drops, MonsterData monster, PlayerEntity player, int times)
    {
        _map.Fell.Clear();
        var animations = Substitute.For<IAnimationManager>();
        for (var i = 0; i < times; i++)
        {
            var mob = new MonsterEntity(monsters, drops, animations, _services, _map, NullLogger.Instance, monster.Id, 1000, 1000);
            if (mob.IsStone) mob.Behaviour = null; // a metin calls its monsters while it is hit; here only what it leaves counts
            mob.Damage(player, EDamageType.NORMAL, int.MaxValue / 2);
            if (!mob.Dead) throw new InvalidOperationException($"monster {monster.Id} did not die");
        }

        return new Dictionary<uint, long>(_map.Fell);
    }

    private static async Task<DropProvider> DropsAsync(IItemManager items, IFileProvider files, Random dice)
    {
        var drops = new DropProvider(NullLogger<DropProvider>.Instance, Options.Create(new GameOptions()), items,
            new ParserService(NullLoggerFactory.Instance, files), files, dice);
        await drops.LoadAsync(TestContext.Current.CancellationToken);
        return drops;
    }

    [Fact]
    public async Task WhatFalls_In100000Kills_IsWhatTheFileSays()
    {
        // one of the list every 100 kills, three times out of four the first; one kill in 150; two together, one kill in 40
        var folder = (_temporary = Directory.CreateTempSubdirectory("qc-drop-tables-")).FullName;
        await File.WriteAllTextAsync(Path.Combine(folder, "mob_drop_item.txt"),
            "Group\ta\n{\n\tType\tKill\n\tMob\t101\n\tkill_drop\t100\n\t1\t10\t1\t750\t0\n\t2\t11\t1\t250\t0\n}\n" +
            "Group\tb\n{\n\tType\tDrop\n\tMob\t101\n\t1\t20\t1\t2.666667\n\t2\t21\t2\t10.000000\n}\n",
            TestContext.Current.CancellationToken);
        var items = Substitute.For<IItemManager>();
        items.GetItem(Arg.Any<uint>()).Returns(c => new ItemData { Id = c.Arg<uint>() });
        items.CreateItem(Arg.Any<ItemData>(), Arg.Any<byte>())
            .Returns(c => new ItemInstance { ItemId = c.Arg<ItemData>().Id, Count = c.Arg<byte>() });
        var monster = new MonsterData { Id = 101, Type = EEntityType.MONSTER, Level = 30, Hp = 100 };
        var monsters = Substitute.For<IMonsterManager>();
        monsters.GetMonster(101).Returns(monster);
        using var files = new PhysicalFileProvider(folder);

        var fell = Kill(monsters, await DropsAsync(items, files, new Random(9)), monster, Player(30), Kills);

        // within 10 % of the file, and more than three standard deviations away from failing by luck
        Near(fell[10], Kills * .0075);
        Near(fell[11], Kills * .0025, .2);
        Near(fell[20], Kills / 150.0, .15);
        Near(fell[21], Kills / 40.0 * 2);

        static void Near(long count, double expected, double part = .13) =>
            ((double)count).Should().BeApproximately(expected, expected * part);
    }

    /// <summary>
    /// The hourly targets of <c>docs/design/items/drop-tables.md</c>: its chances, for made-up monsters of one level, 100,000 deaths by the server's
    /// own code, and what that makes in the document's hour. A target of 0 is a rule (who never gives it) and has to be 0.
    /// </summary>
    [Theory]
    [InlineData(25), InlineData(45), InlineData(55), InlineData(65), InlineData(75), InlineData(85), InlineData(95)] // one of each range the tables tell apart
    public async Task AnHour_GivesTheTargetsOfTheDocument(byte level)
    {
        const int Draws = 20;
        string[] ranks = ["Pawn", "Strong pawn", "Knight", "Strong knight", "Metin", "Boss"];
        var targets = Table("hourly targets").Where(r => Within(r["Levels"], level)).ToList();
        var chances = Table("chances").Where(r => Within(r["Monsters of level"], level)).ToList();
        var hour = Table("an hour").Single(r => Within(r["Levels"], level));
        targets.Should().NotBeEmpty();

        // Every chance is in the file Draws times, so that a thing of one kill in 700 is within 10 % by its chance and not by luck.
        // Item 10 is the first target, 11 the second...; monster 101 is a pawn, 102 a strong pawn...
        var text = new System.Text.StringBuilder();
        for (var rank = 0; rank < ranks.Length; rank++)
        {
            text.Append(CultureInfo.InvariantCulture, $"Group\tg{rank}\n{{\n\tType\tDrop\n\tMob\t{101 + rank}\n");
            var line = 0;
            for (var i = 0; i < targets.Count * Draws; i++)
                foreach (var row in chances.Where(r => r["Item"] == targets[i % targets.Count]["Item"] && Number(r[ranks[rank]]) > 0))
                    text.Append(CultureInfo.InvariantCulture, $"\t{++line}\t{10 + i % targets.Count}\t{row["Count"]}\t{Number(row[ranks[rank]]) * 400:F6}\n");
            text.Append("}\n");
        }

        var folder = (_temporary = Directory.CreateTempSubdirectory("qc-drop-tables-")).FullName;
        await File.WriteAllTextAsync(Path.Combine(folder, "mob_drop_item.txt"), text.ToString(), TestContext.Current.CancellationToken);
        var items = Substitute.For<IItemManager>();
        items.GetItem(Arg.Any<uint>()).Returns(c => new ItemData { Id = c.Arg<uint>() });
        items.CreateItem(Arg.Any<ItemData>(), Arg.Any<byte>())
            .Returns(c => new ItemInstance { ItemId = c.Arg<ItemData>().Id, Count = c.Arg<byte>() });
        using var files = new PhysicalFileProvider(folder);
        var drops = await DropsAsync(items, files, new Random(9));
        var hunter = Player(level);

        var found = new double[targets.Count];
        for (var rank = 0; rank < ranks.Length; rank++)
        {
            var monster = new MonsterData { Id = (uint)(101 + rank), Type = ranks[rank] == "Metin" ? EEntityType.STONE : EEntityType.MONSTER, Level = level, Hp = 100 };
            var monsters = Substitute.For<IMonsterManager>();
            monsters.GetMonster(monster.Id).Returns(monster);
            var times = Kills / ranks.Length + 1;
            var fell = Kill(monsters, drops, monster, hunter, times);
            var anHour = ranks[rank] switch
            {
                "Metin" => Number(hour["Metins"]),
                "Boss" => Number(hour["Bosses"]),
                var common => Number(hour["Kills"]) * Number(hour[common])
            };
            for (var i = 0; i < found.Length; i++) found[i] += fell.GetValueOrDefault((uint)(10 + i)) * anHour / times / Draws;
        }

        for (var i = 0; i < found.Length; i++)
        {
            var target = targets[i]["Per hour"].Split('\u2013'); // one number, or from-to
            found[i].Should().BeInRange(Number(target[0]) * .9, Number(target[^1]) * 1.1, "it is the target of {0} at level {1}", targets[i]["Item"], level);
        }
    }

    /// <summary>The rows of a marked table of the document, as column and cell</summary>
    private static List<Dictionary<string, string>> Table(string name)
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder is not null && !File.Exists(Path.Combine(folder.FullName, "docs", "design", "items", "drop-tables.md"))) folder = folder.Parent;
        var lines = File.ReadLines(Path.Combine(folder!.FullName, "docs", "design", "items", "drop-tables.md"))
            .SkipWhile(l => l != $"<!-- table: {name} -->").Skip(1).TakeWhile(l => l.StartsWith('|'))
            .Select(l => l.Trim('|').Split('|', StringSplitOptions.TrimEntries)).ToList();
        lines.Should().HaveCountGreaterThan(2, "the document has the table {0}", name);
        return lines.Skip(2).Select(cells => lines[0].Zip(cells).ToDictionary(c => c.First, c => c.Second)).ToList();
    }

    private static bool Within(string levels, int level)
    {
        var ends = levels.Split('\u2013').Select(n => int.Parse(n, CultureInfo.InvariantCulture)).ToArray();
        return level >= ends[0] && level <= ends[^1];
    }

    /// <summary>1/120, 1.5 or 15 % as a number; a dash is none</summary>
    private static double Number(string cell)
    {
        if (cell == "\u2014") return 0;
        var parts = cell.TrimEnd('%', ' ').Split('/').Select(n => double.Parse(n, NumberStyles.Number, CultureInfo.InvariantCulture)).ToArray();
        return parts[0] / (parts.Length > 1 ? parts[1] : 1) / (cell.EndsWith('%') ? 100 : 1);
    }

    /// <summary>
    /// The operator's own files: 100,000 kills in each ten levels, shared by the monsters of those levels that have drops.
    /// <c>tools/analysis/drop_tables.py --counts</c> compares the count with the document.
    /// </summary>
    [Fact]
    public async Task TheOperatorsFiles_AreCounted()
    {
        var folder = Environment.GetEnvironmentVariable(DataVariable);
        var output = Environment.GetEnvironmentVariable(CountsVariable);
        if (folder is null || output is null) Assert.Skip($"needs {DataVariable} and {CountsVariable}");

        using var files = new PhysicalFileProvider(Path.GetFullPath(folder));
        var items = new ItemManager(NullLogger<ItemManager>.Instance, files, Options.Create(new GameOptions()));
        var monsters = new MonsterManager(NullLogger<MonsterManager>.Instance, files);
        await monsters.LoadAsync(TestContext.Current.CancellationToken);
        var drops = await DropsAsync(items, files, new Random(9));

        var lines = new List<string> { "monster\tkills\titem\tcount" };
        var bands = monsters.GetMonsters()
            .Where(m => m.Type is EEntityType.MONSTER or EEntityType.STONE && (drops.GetMonsterDropsForMob(m.Id) is not null || drops.GetDropItemsGroupForMob(m.Id) is not null))
            .GroupBy(m => m.Level / 10).OrderBy(g => g.Key);
        foreach (var band in bands)
        {
            var share = Kills / band.Count() + 1;
            var hunters = band.Select(m => m.Level).Distinct().ToDictionary(level => level, Player);
            foreach (var monster in band)
            {
                var fell = Kill(monsters, drops, monster, hunters[monster.Level], share);
                lines.AddRange(fell.Select(f => string.Create(CultureInfo.InvariantCulture, $"{monster.Id}\t{share}\t{f.Key}\t{f.Value}")));
            }
        }

        lines.Should().HaveCountGreaterThan(1);
        await File.WriteAllLinesAsync(output, lines, TestContext.Current.CancellationToken);
    }

    /// <summary>A map that only counts what falls on it (a substitute would remember every call of a million deaths)</summary>
    private sealed class Ground : IMap
    {
        private uint _vid = 100;

        public Ground()
        {
            World = Substitute.For<IWorld>();
            World.GenerateVid().Returns(_ => _vid++);
        }

        public Dictionary<uint, long> Fell { get; } = [];
        public string Name => "ground";
        public Coordinates Position => default;
        public uint UnitX => 0;
        public uint UnitY => 0;
        public uint Width => 1;
        public uint Height => 1;
        public IWorld World { get; }
        public IReadOnlyCollection<IEntity> Entities => [];
        public TownCoordinates? TownCoordinates => null;
        public IEntity? GetEntity(uint vid) => null;
        public void SpawnEntity(IEntity entity) { }
        public void DespawnEntity(IEntity entity) { }
        public bool IsPositionInside(int x, int y) => true;
        public void Update(TickContext ctx) { }

        public void AddGroundItem(ItemInstance item, int x, int y, uint amount = 0, string? ownerName = null, TimeSpan? lifetime = null) =>
            Fell[item.ItemId] = Fell.GetValueOrDefault(item.ItemId) + (item.ItemId == 1 ? amount : item.Count);
    }
}
