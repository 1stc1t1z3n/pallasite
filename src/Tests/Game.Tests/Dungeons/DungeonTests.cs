using AwesomeAssertions;
using NSubstitute;
using Microsoft.Extensions.DependencyInjection;
using Pallasite;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Players;
using Pallasite.API.Packets;
using Pallasite.Game;
using Pallasite.Game.Dungeons;
using Pallasite.API.Game.Types;
using Pallasite.Game.Extensions;
using Pallasite.Game.Persistence;
using Pallasite.Game.Persistence.Entities;
using Pallasite.Game.World;
using Pallasite.Game.World.Entities;
using Pallasite.Tests;

namespace Game.Tests;

/// <summary>DG-03b: the file of a dungeon, and what the guard refuses before anything is made</summary>
public sealed class DungeonTests : IDisposable
{
    private const string Good = """
        { "id": "cave", "map": "test_map",
          "entry": { "npc": 9000, "minLevel": 5, "maxLevel": 50, "minPlayers": 1, "maxPlayers": 4, "x": 500, "y": 500 },
          "exit": { "map": "test_map", "x": 600, "y": 600 },
          "timeLimitSeconds": 600 }
        """;

    private readonly TickWorld _tick = new(0, 0);
    private uint _nextId = 900;

    public DungeonTests() => Portals.WarpSeconds = 0; // a player who has just come in may use the guard, unless a test says otherwise

    private PortalOptions Portals => _tick.Get<Microsoft.Extensions.Options.IOptions<GameOptions>>().Value.Portals;

    public void Dispose() => _tick.Dispose();

    /// <summary>Validates: a fault stops the start</summary>
    private static void Validated(DungeonManager manager, Pallasite.API.Game.World.IWorld world)
    {
        manager.Validate(world);
    }

    private DungeonManager Manager => _tick.Get<DungeonManager>();

    // the manager of the DI has the world of the container, not the one of the TickWorld: this one has this world, for the way in
    private DungeonManager? _mine;

    private DungeonManager Mine => _mine ??= new(Microsoft.Extensions.Logging.Abstractions.NullLogger<DungeonManager>.Instance,
        new Microsoft.Extensions.FileProviders.NullFileProvider(), _tick.World, _tick.Get<Microsoft.Extensions.Options.IOptions<GameOptions>>(),
        _tick.Get<Pallasite.API.Core.Timekeeping.ServerClock>());

    private (PlayerEntity Player, FakeConnection Connection) NewPlayer(int level = 10, bool staff = false)
    {
        var data = new PlayerData
        {
            Id = _nextId++, Name = $"D{_nextId}", PlayerClass = EPlayerClassGendered.NINJA_FEMALE, PositionX = 40_000, PositionY = 40_000
        };
        AddRow(data);
        var connection = new FakeConnection(_tick.Get<IServerBase>());
#pragma warning disable CA2000 // the world owns it
        var player = ActivatorUtilities.CreateInstance<PlayerEntity>(_tick.Get<IServiceProvider>(), _tick.World, data, connection);
#pragma warning restore CA2000
        connection.Player = player;
        player.SetPoint(EPoint.LEVEL, (uint)level);
        if (staff) player.Groups.Add(Guid.NewGuid());
        _tick.World.SpawnEntity(player);
        _tick.Tick();
        return (player, connection);
    }

    // without its row the write-behind refuses the first save ("selected again"), the player is closed by it, and a test that expects it open
    // loses a race with the background writer (WhoFights_CannotLeaveByItsOwnWill failed in CI for this)
    private void AddRow(PlayerData data)
    {
        using var scope = _tick.Get<IServiceProvider>().CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
        db.Players.Add(new Player
        {
            Id = data.Id, AccountId = Guid.NewGuid(), Name = data.Name, Empire = EEmpire.CHUNJO, CreatedAt = default,
            UpdatedAt = default, PlayerClass = (byte)data.PlayerClass, SkillGroup = 0, PlayTime = 0, Level = 1, Experience = 0,
            Gold = 0, St = 0, Ht = 0, Dx = 0, Iq = 0, PositionX = data.PositionX, PositionY = data.PositionY, Health = 1, Mana = 1,
            Stamina = 0, BodyPart = 0, HairPart = 0, GivenStatusPoints = 0, AvailableStatusPoints = 0, AvailableSkillPoints = 0
        });
        db.SaveChanges();
    }

    private static string Without(string field, string replacement = "") => Good.Replace(field, replacement);

    [Fact]
    public void AGoodFile_IsRead()
    {
        var file = DungeonFile.Parse("cave.json", Good);

        file.Id.Should().Be("cave");
        file.Entry.Should().Be(new DungeonEntry(9000, 5, 50, 1, 4, 500, 500));
        file.Exit.Should().Be(new DungeonExit("test_map", 600, 600));
        file.TimeLimitSeconds.Should().Be(600);
    }

    [Theory]
    [InlineData("\"id\": \"cave\"", "\"id\": \"Cave 1\"", "id")]
    [InlineData("\"timeLimitSeconds\": 600", "\"timeLimitSeconds\": 0", "timeLimitSeconds")]
    [InlineData("\"timeLimitSeconds\": 600", "\"timeLimitSeconds\": 99999999", "no copy lives for ever")]
    [InlineData("\"minLevel\": 5, \"maxLevel\": 50", "\"minLevel\": 60, \"maxLevel\": 50", "minLevel")]
    [InlineData("\"minPlayers\": 1, \"maxPlayers\": 4", "\"minPlayers\": 1, \"maxPlayers\": 9", "minPlayers")]
    [InlineData("\"npc\": 9000", "\"npc\": 0", "guard")]
    [InlineData("\"x\": 500, \"y\": 500", "\"x\": -1, \"y\": 500", "coordinate")]
    [InlineData("\"timeLimitSeconds\": 600", "\"timeLimitSeconds\": 600, \"phases\": [{ \"at\": { \"x\": 1, \"y\": 1 } }]", "phases")]
    [InlineData("\"exit\": { \"map\": \"test_map\", \"x\": 600, \"y\": 600 },", "", "exit")]
    [InlineData("{ \"id\"", "{ \"id\" ?", "line")]
    public void AFileThatIsWrong_StopsTheStart_WithTheFileAndTheReason(string find, string replace, string why)
    {
        var act = () => DungeonFile.Parse("cave.json", Good.Replace(find, replace));

        act.Should().Throw<FatalLoadException>().Which.Message.Should().Contain("dungeons/cave.json").And.Contain(why);
    }

    [Fact]
    public void AnEntryThatIsOutsideTheMap_OrOnAnotherProcess_StopsTheStart()
    {
        void Check(string json)
        {
            Manager.Set([DungeonFile.Parse("cave.json", json)]);
            Validated(Manager, _tick.World);
        }

        ((Action)(() => Check(Good.Replace("\"x\": 500, \"y\": 500", "\"x\": 999999, \"y\": 500")))).Should().Throw<FatalLoadException>()
            .Which.Message.Should().Contain("entry is outside");
        ((Action)(() => Check(Good.Replace("\"exit\": { \"map\": \"test_map\"", "\"exit\": { \"map\": \"nowhere\""))))
            .Should().Throw<FatalLoadException>().Which.Message.Should().Contain("not a map of this process");
        ((Action)(() => Check(Good.Replace("\"id\": \"cave\", \"map\": \"test_map\"", "\"id\": \"cave\", \"map\": \"nowhere\"").Replace("\"entry\": {", "\"entry\": { \"map\": \"test_map\","))))
            .Should().Throw<FatalLoadException>().Which.Message.Should().Contain("dungeons/cave").And.Contain("map nowhere");
        ((Action)(() => Check(Good))).Should().NotThrow();
    }

    [Theory]
    [InlineData(9000, false)] // the spawns of the map put the guard: nobody is stopped
    [InlineData(9999, true)]  // the map has spawns and none puts the guard: nobody can enter
    public void AGuardThatTheSpawnsOfItsMapDoNotPut_StopsTheStart(uint spawned, bool refused)
    {
        var map = (Pallasite.Game.World.Map)_tick.World.GetMapByName("test_map")!;
        var spawns = (List<Pallasite.Game.World.SpawnPoint>)typeof(Pallasite.Game.World.Map)
            .GetField("_spawnPoints", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(map)!;
        spawns.Add(new Pallasite.Game.World.SpawnPoint { Type = Pallasite.API.Game.Types.Monsters.ESpawnPointType.MONSTER, Monster = spawned });
        try
        {
            Manager.Set([DungeonFile.Parse("cave.json", Good.Replace("\"npc\": 9000", "\"npc\": 9000"))]);

            var act = () => Validated(Manager, _tick.World);

            if (refused) act.Should().Throw<FatalLoadException>().Which.Message.Should().Contain("dungeons/cave").And.Contain("guard 9000").And.Contain("does not stand");
            else act.Should().NotThrow();
        }
        finally
        {
            spawns.Clear();
        }
    }

    /// <summary>The guard is put by a spawn point of a group (as leader or member), or of a collection of groups: the start does not stop; a group without it does</summary>
    [Theory]
    [InlineData("group-leader", 9000, false)]
    [InlineData("group-member", 9000, false)]
    [InlineData("collection", 9000, false)]
    [InlineData("group-other", 9999, true)]
    [InlineData("collection-other", 9999, true)]
    public void AGuardInAGroupOrACollection_IsOnItsMap_AndAGroupWithoutHimIsNot(string how, uint guard, bool refused)
    {
        var world = (Pallasite.Game.World.World)_tick.World;
        var worldType = typeof(Pallasite.Game.World.World);
        var groups = (Dictionary<uint, Pallasite.API.Game.World.SpawnGroup>)worldType.GetField("_groups", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(world)!;
        var collections = (Dictionary<uint, Pallasite.API.Game.World.SpawnGroupCollection>)worldType.GetField("_groupCollections", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(world)!;
        var map = (Pallasite.Game.World.Map)world.GetMapByName("test_map")!;
        var spawns = (List<Pallasite.Game.World.SpawnPoint>)typeof(Pallasite.Game.World.Map)
            .GetField("_spawnPoints", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(map)!;
        ArgumentNullException.ThrowIfNull(how);
        var asLeader = how == "group-leader";
        groups[777] = new Pallasite.API.Game.World.SpawnGroup
        {
            Id = 777, Leader = asLeader ? guard : 1, Members = [new Pallasite.API.Game.World.SpawnMember { Id = asLeader ? 2u : guard }],
        };
        var type = Pallasite.API.Game.Types.Monsters.ESpawnPointType.GROUP;
        if (how.StartsWith("collection", StringComparison.Ordinal))
        {
            collections[888] = new Pallasite.API.Game.World.SpawnGroupCollection { Id = 888, Groups = [new Pallasite.API.Game.World.SpawnGroupCollectionMember { Id = 777, Probability = 1f }] };
            type = Pallasite.API.Game.Types.Monsters.ESpawnPointType.GROUP_COLLECTION;
        }

        spawns.Add(new Pallasite.Game.World.SpawnPoint { Type = type, Monster = type == Pallasite.API.Game.Types.Monsters.ESpawnPointType.GROUP ? 777u : 888u });
        try
        {
            Manager.Set([DungeonFile.Parse("cave.json", Good)]);

            var act = () => Validated(Manager, _tick.World);

            if (refused) act.Should().Throw<FatalLoadException>().Which.Message.Should().Contain("guard 9000").And.Contain("does not stand");
            else act.Should().NotThrow();
        }
        finally
        {
            spawns.Clear();
            groups.Remove(777);
            collections.Remove(888);
        }
    }

    [Theory]
    [InlineData(300, 300, false)] // the whole square around the point is a wall
    [InlineData(330, 300, true)]  // free ground a little way off: the draw finds it
    public void ASpawnPointWithNoFreeGround_StopsTheStart_NotTheMiddleOfARun(int x, int y, bool fine)
    {
        using var walled = new TickWorld(0, 0, ground: c => c.X is >= 29_000 and < 31_000 && c.Y is >= 29_000 and < 31_000 ? EMapAttributes.BLOCK : EMapAttributes.NONE);
        var manager = new DungeonManager(Microsoft.Extensions.Logging.Abstractions.NullLogger<DungeonManager>.Instance,
            new Microsoft.Extensions.FileProviders.NullFileProvider(), walled.World, walled.Get<Microsoft.Extensions.Options.IOptions<GameOptions>>(),
            walled.Get<Pallasite.API.Core.Timekeeping.ServerClock>());
        manager.Set([DungeonFile.Parse("cave.json", Good.Replace("\"timeLimitSeconds\": 600", $$"""
            "timeLimitSeconds": 600,
            "phases": [ { "at": { "x": 500, "y": 500 }, "spawn": [ { "monster": 42, "x": {{x}}, "y": {{y}} } ], "until": { "killed": "all" } } ]
            """))]);

        var act = () => Validated(manager, walled.World);

        if (fine) act.Should().NotThrow();
        else act.Should().Throw<FatalLoadException>().Which.Message.Should().Contain("dungeons/cave").And.Contain("phases[0]").And.Contain("no ground");
    }

    [Fact]
    public void WhatAnotherChannelSays_IsBounded_AndForgottenWhenItsTimeIsOver()
    {
        var time = new Microsoft.Extensions.Time.Testing.FakeTimeProvider();
        var account = Guid.NewGuid();
        DungeonManager Manager(string? credential) => new(Microsoft.Extensions.Logging.Abstractions.NullLogger<DungeonManager>.Instance,
            new Microsoft.Extensions.FileProviders.NullFileProvider(), _tick.World, _tick.Get<Microsoft.Extensions.Options.IOptions<GameOptions>>(),
            new Pallasite.API.Core.Timekeeping.ServerClock(time), configuration: new Microsoft.Extensions.Configuration.ConfigurationBuilder()
                .Add(new Microsoft.Extensions.Configuration.Memory.MemoryConfigurationSource { InitialData = [new("Auth:Credential", credential)] }).Build());
        var manager = Manager(new string('k', 32));
        DungeonLimitsMessage Says(int live, int count = 1) => new()
        {
            Owner = Guid.NewGuid(), Accounts = [.. Enumerable.Range(0, count).Select(_ => new DungeonLimitsMessage.OfAccount { Account = account, Live = live })],
        };

        manager.Hear(Says(int.MaxValue, 3));
        manager.Hear(Says(int.MaxValue));
        manager.LiveElsewhere(account).Should().Be(DungeonManager.MaxLive, "no sum wraps");
        manager.Hear(Says(1, DungeonManager.MaxSaid + 1));
        manager.Hear(new() { Owner = Guid.NewGuid(), Accounts = null! });
        manager.Hear(new() { Owner = Guid.NewGuid(), Addresses = [null!] });
        manager.Heard.Should().Be(2, "what is not usable is refused");

        time.Advance(TimeSpan.FromSeconds(16));
        manager.LiveElsewhere(account).Should().Be(0);
        manager.Hear(Says(-5));
        manager.Heard.Should().Be(1, "the old ones are gone");
        manager.LiveElsewhere(account).Should().Be(0);

        var address = System.Net.IPAddress.Parse("203.0.113.9");
        var key = manager.AddressKeyOf(address);
        key.Should().Be(Manager(new string('k', 32)).AddressKeyOf(address.MapToIPv6()), "the same on every process");
        key.Should().NotContain("203.0.113").And.NotBe(Manager(new string('x', 32)).AddressKeyOf(address)).And.NotBe(Manager(null).AddressKeyOf(address));
        manager.AddressKeyOf(null).Should().BeNull();
    }

    private DungeonManager ManagerOver(Microsoft.Extensions.FileProviders.IFileProvider files) => new(Microsoft.Extensions.Logging.Abstractions.NullLogger<DungeonManager>.Instance,
        files, _tick.World,
        _tick.Get<Microsoft.Extensions.Options.IOptions<Pallasite.Game.Extensions.GameOptions>>(), _tick.Get<Pallasite.API.Core.Timekeeping.ServerClock>());

    private async Task<string> LoadFaultAsync(params (string Name, string Json)[] written)
    {
        var folder = Directory.CreateTempSubdirectory("qc-dungeons-");
        try
        {
            Directory.CreateDirectory(Path.Combine(folder.FullName, "dungeons"));
            foreach (var (name, json) in written) await File.WriteAllTextAsync(Path.Combine(folder.FullName, "dungeons", name), json, TestContext.Current.CancellationToken);
            using var files = new Microsoft.Extensions.FileProviders.PhysicalFileProvider(folder.FullName);
            var act = async () => await ManagerOver(files).LoadAsync(TestContext.Current.CancellationToken);
            return (await act.Should().ThrowAsync<FatalLoadException>()).Which.Message;
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    [Theory]
    [InlineData("\"other\"", 9000, "the guard 9000")]
    [InlineData("\"cave\"", 9001, "the id cave")]
    public async Task TwoFilesWithTheSameIdOrTheSameGuard_StopTheStart_AndTheFaultNamesBothAsync(string second, uint npc, string why)
    {
        var message = await LoadFaultAsync(("a.json", Good),
            ("b.json", Good.Replace("\"cave\"", second).Replace("9000", npc.ToString(System.Globalization.CultureInfo.InvariantCulture))));

        message.Should().Contain("b.json").And.Contain("a.json").And.Contain(why).And.Contain("--check-dungeons");
    }

    [Fact]
    public async Task TwoFaultyFiles_GiveBothFaultsInOneMessageAsync()
    {
        var message = await LoadFaultAsync(("a.json", "{ not json"), ("b.json", Good.Replace("\"timeLimitSeconds\": 600", "\"timeLimitSeconds\": 1")));

        message.Should().Contain("a.json").And.Contain("b.json").And.Contain("/timeLimitSeconds");
    }

    [Fact]
    public async Task AFaultInAFileThatIsOff_StopsTheStartAsync()
    {
        var message = await LoadFaultAsync(("a.json", Good.Replace("\"id\": \"cave\",", "\"id\": \"cave\", \"enabled\": false, \"deaths\": 99,")));

        message.Should().Contain("a.json").And.Contain("/deaths");
    }

    [Fact]
    public async Task AFileThatCannotBeRead_StopsTheStartAsync()
    {
        var info = Substitute.For<Microsoft.Extensions.FileProviders.IFileInfo>();
        info.Name.Returns("broken.json");
        info.IsDirectory.Returns(false);
        info.CreateReadStream().Returns(_ => throw new IOException("the disk said no"));
        var folder = Substitute.For<Microsoft.Extensions.FileProviders.IDirectoryContents>();
        folder.Exists.Returns(true);
        folder.GetEnumerator().Returns(_ => new List<Microsoft.Extensions.FileProviders.IFileInfo> { info }.GetEnumerator());
        var files = Substitute.For<Microsoft.Extensions.FileProviders.IFileProvider>();
        files.GetDirectoryContents("dungeons").Returns(folder);

        var act = async () => await ManagerOver(files).LoadAsync(TestContext.Current.CancellationToken);

        (await act.Should().ThrowAsync<FatalLoadException>()).Which.Message.Should().Contain("broken.json");
    }

    [Fact]
    public void ADungeonThatIsOff_IsStillCheckedAgainstTheWorld_ForItsExit_AndItsPrizesCountForTheCap()
    {
        var off = Good.Replace("\"id\": \"cave\",", "\"id\": \"cave\", \"enabled\": false,").Replace("\"exit\": { \"map\": \"test_map\"", "\"exit\": { \"map\": \"nowhere\"");
        Manager.Set([DungeonFile.Parse("cave.json", off)]);
        var world = Substitute.For<Pallasite.API.Game.World.IWorld>(); // the maps of this one are all "not a map of this process" but the dungeon's own
        world.GetMapByName("test_map").Returns(_ => _tick.World.GetMapByName("test_map"));
        var act = () => Validated(Manager, world);
        act.Should().Throw<FatalLoadException>().Which.Message.Should().Contain("dungeons/cave").And.Contain("exit.map nowhere");

        var many = Enumerable.Range(0, 40).Select(i => DungeonFile.Parse($"d{i}.json", Good
            .Replace("\"id\": \"cave\",", $"\"id\": \"d{i}\", \"enabled\": {(i % 2 == 0 ? "true" : "false")}, \"prize\": {{ \"perDay\": 1, \"yang\": 5 }}, \"phases\": [ {{ \"at\": {{ \"x\": 500, \"y\": 500 }}, \"spawn\": [ {{ \"monster\": 42, \"x\": 500, \"y\": 500 }} ], \"until\": {{ \"killed\": \"all\" }} }} ],")
            .Replace("\"npc\": 9000", $"\"npc\": {9000 + i}"))).ToList();
        Manager.Set(many);
        var cap = () => Validated(Manager, _tick.World);
        cap.Should().Throw<FatalLoadException>().Which.Message.Should().Contain("have a prize");
    }

    [Fact]
    public async Task AFileOverTheSize_IsRefusedBeforeItIsReadAsync()
    {
        var message = await LoadFaultAsync(("a.json", Good + new string(' ', DungeonCheck.MaxBytes)));

        message.Should().Contain("a.json").And.Contain("at most");
    }

    [Fact]
    public async Task ADungeonThatIsOff_IsNoWayIn_ButItsPrizeStaysClaimable_AndItsExitStaysAsync()
    {
        var folder = Directory.CreateTempSubdirectory("qc-dungeons-");
        try
        {
            Directory.CreateDirectory(Path.Combine(folder.FullName, "dungeons"));
            var off = Good.Replace("\"id\": \"cave\",", "\"id\": \"cave\", \"enabled\": false, \"prize\": { \"perDay\": 1, \"yang\": 500 }, \"phases\": [ { \"at\": { \"x\": 500, \"y\": 500 }, \"spawn\": [ { \"monster\": 42, \"x\": 500, \"y\": 500 } ], \"until\": { \"killed\": \"all\" } } ],");
            await File.WriteAllTextAsync(Path.Combine(folder.FullName, "dungeons", "a.json"), off, TestContext.Current.CancellationToken);
            using var files = new Microsoft.Extensions.FileProviders.PhysicalFileProvider(folder.FullName);
            var manager = ManagerOver(files);
            await manager.LoadAsync(TestContext.Current.CancellationToken);

            manager.Count.Should().Be(0);
            manager.GetByNpc(9000).Should().BeNull("no way in");
            manager.PrizeOf("cave")!.Yang.Should().Be(500, "what waits is still given");
            manager.PrizeOf("nobody").Should().BeNull("an id that no file has");
            manager.ExitOf("test_map").Should().NotBeNull("a player saved inside comes out");
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    [Fact]
    public void TheMapOfADungeonThatIsOff_DoesNotCloseATownThatAFileUsesAsAGuardOrAnExit()
    {
        var town = Good.Replace("\"id\": \"cave\", \"map\": \"test_map\"", "\"id\": \"cave\", \"enabled\": false, \"map\": \"town\"").Replace("\"npc\": 9000", "\"npc\": 9000, \"map\": \"base\"");
        Manager.Set([DungeonFile.Parse("a.json", town)]);
        Manager.IsOnlyCopied("town").Should().BeTrue("a dungeon that is off keeps its base map closed");

        var open = town.Replace("\"exit\": { \"map\": \"test_map\"", "\"exit\": { \"map\": \"town\"");
        Manager.Set([DungeonFile.Parse("a.json", open)]);
        Manager.IsOnlyCopied("town").Should().BeFalse("it is the way out of a file: walked");

        var guard = Good.Replace("\"id\": \"cave\", \"map\": \"test_map\"", "\"id\": \"cave\", \"enabled\": false, \"map\": \"town\"").Replace("\"npc\": 9000", "\"npc\": 9000, \"map\": \"town\"");
        Manager.Set([DungeonFile.Parse("a.json", guard)]);
        Manager.IsOnlyCopied("town").Should().BeFalse("a guard stands on it");
    }

    [Fact]
    public async Task AFolderOfGoodFiles_IsRead_AndNoFolderMeansNoDungeonAsync()
    {
        var folder = Directory.CreateTempSubdirectory("qc-dungeons-");
        try
        {
            using var files = new Microsoft.Extensions.FileProviders.PhysicalFileProvider(folder.FullName);
            var none = ManagerOver(files);
            await none.LoadAsync(TestContext.Current.CancellationToken);
            none.Count.Should().Be(0, "nothing of this exists for a player");

            Directory.CreateDirectory(Path.Combine(folder.FullName, "dungeons"));
            await File.WriteAllTextAsync(Path.Combine(folder.FullName, "dungeons", "a.json"), Good, TestContext.Current.CancellationToken);
            var one = ManagerOver(files);
            await one.LoadAsync(TestContext.Current.CancellationToken);

            one.Count.Should().Be(1);
            one.GetByNpc(9000)!.Id.Should().Be("cave");
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    [Theory]
    [InlineData(1, 4, 3, "level")]
    [InlineData(2, 4, 10, "players")]
    [InlineData(1, 4, 99, "level")]
    public void TheGuardRefuses_WhatDoesNotFit_AndMakesNothing(int minPlayers, int maxPlayers, int level, string _)
    {
        var file = DungeonFile.Parse("cave.json", Good.Replace("\"minPlayers\": 1, \"maxPlayers\": 4", $"\"minPlayers\": {minPlayers}, \"maxPlayers\": {maxPlayers}"));
        Manager.Set([file]);
        var (leader, _) = NewPlayer(level);

        Manager.TryEnter(leader, file).Should().BeFalse();

        _tick.World.Copies.Should().BeEmpty();
        _tick.World.PlaceCount.Should().Be(0);
        leader.WarpTo.Should().BeNull();
    }

    [Fact]
    public void TheGuardMap_IsTheMapOfTheDungeon_UnlessTheEntryNamesAnother()
    {
        DungeonFile.Parse("cave.json", Good).GuardMap.Should().Be("test_map");
        var other = Good.Replace("\"npc\": 9000,", "\"npc\": 9000, \"map\": \"village\",");
        DungeonFile.Parse("cave.json", other).GuardMap.Should().Be("village");
        DungeonFile.Parse("cave.json", other).Map.Should().Be("test_map", "what is copied does not change");
        var empty = Good.Replace("\"npc\": 9000,", "\"npc\": 9000, \"map\": \" \",");
        var act = () => DungeonFile.Parse("cave.json", empty);
        act.Should().Throw<FatalLoadException>().WithMessage("*entry.map*");
    }

    [Fact]
    public void AMemberInAMarketWindow_StopsTheParty()
    {
        var file = DungeonFile.Parse("cave.json", Good);
        var (leader, _) = NewPlayer();
        leader.MarketBusy = true;

        Mine.TryEnter(leader, file).Should().BeFalse();

        _tick.World.Copies.Should().BeEmpty();
    }

    [Fact]
    public void AnAccount_CannotHoldMoreCopiesThanTheLimit_WhoeverCameIn()
    {
        var options = _tick.Get<Microsoft.Extensions.Options.IOptions<GameOptions>>().Value.Dungeons;
        (options.EntryEverySeconds, options.MaxLivePerAccount) = (0, 1);
        var file = DungeonFile.Parse("cave.json", Good);
        var (first, _) = NewPlayer();
        var (second, secondConnection) = NewPlayer();

        Mine.TryEnter(first, file).Should().BeTrue();
        var sent = secondConnection.Sent;
        Mine.TryEnter(second, file).Should().BeFalse("the account has a copy open");

        _tick.World.Copies.Should().ContainSingle();
        secondConnection.Sent.Should().BeGreaterThan(sent, "it is told why");
    }

    [Fact]
    public void AnAddress_CannotHoldMoreCopiesThanTheLimit_AndStaffAreNotCounted()
    {
        var options = _tick.Get<Microsoft.Extensions.Options.IOptions<GameOptions>>().Value.Dungeons;
        (options.EntryEverySeconds, options.MaxLivePerAccount, options.MaxLivePerAddress) = (0, 10, 1);
        var file = DungeonFile.Parse("cave.json", Good);
        var (first, _) = NewPlayer();
        var (second, secondConnection) = NewPlayer();
        var (staff, _) = NewPlayer(staff: true);

        Mine.TryEnter(first, file).Should().BeTrue();
        var sent = secondConnection.Sent;
        Mine.TryEnter(second, file).Should().BeFalse("the address has a copy open");
        secondConnection.Sent.Should().BeGreaterThan(sent, "it is told why");
        Mine.TryEnter(staff, file).Should().BeTrue("staff are not counted");
        _tick.World.Copies.Should().HaveCount(2);

        options.MaxLivePerAddress = 0;
        Mine.TryEnter(second, file).Should().BeTrue("0 is no limit");
    }

    [Fact]
    public void ACopyOfADungeon_NobodyIsInAnyMore_ClosesSoon_AndNotAfterTheIdleTimeOfAnyCopy()
    {
        var file = DungeonFile.Parse("cave.json", Good);
        Manager.Set([file]);
        var (leader, _) = NewPlayer();
        Mine.TryEnter(leader, file).Should().BeTrue("the warp is refused here, so the place goes and nobody is in the copy");
        var copy = _tick.World.Copies.Should().ContainSingle().Subject;
        copy.IdleLimit.Should().Be(TimeSpan.FromSeconds(15));

        for (var i = 0; i < 20; i++) _tick.Tick(1_000);

        _tick.World.Copies.Should().BeEmpty("15 seconds empty, long before the 300 of the other copies");
    }

    [Fact]
    public void AWarpOutOfACopy_EndsThePlace_AndTheFightHoldsTheWayHomeOfAnNpc()
    {
        ((FakeServer)_tick.Get<IServerBase>()).Port = 1; // somebody serves the destination of a warp
        _tick.Get<Microsoft.Extensions.Options.IOptions<Pallasite.Game.Extensions.GameOptions>>().Value.Portals.WarpSeconds = 0; // the waits have their own tests
        var (player, _) = NewPlayer();
        var copy = _tick.World.MakeCopy("test_map", 10)!;
        _tick.World.Enter(player.Player.Id, copy, (50_000, 50_000), (60_000, 60_000));
        player.NoteFight();
        player.TryTravel(70_000, 70_000, afterFight: true).Should().BeFalse("an NPC's way home is no escape from a fight");
        player.CopyPlace.Should().NotBeNull();

        player.TryTravel(70_000, 70_000); // a portal does not ask for the fight to be over
        _tick.Tick(100);
        player.WarpTo.Should().Be((70_000, 70_000));

        player.CopyPlace.Should().BeNull();
        _tick.World.PlaceOf(player.Player.Id).Should().BeNull("the place ended with the warp");
    }

    [Fact]
    public async Task ACampfire_IsNotLitInTheCopyOfADungeon_AndTheItemStays()
    {
        _tick.Get<Microsoft.Extensions.Options.IOptions<GameOptions>>().Value.Fishing.CampfireVnum = 1;
        Pallasite.Game.Fishing.FishingFile.TryParse("{ \"campfireItem\": 27450 }", out var file, out var error).Should().BeTrue(error);
        var fishing = _tick.Get<Pallasite.Game.Fishing.FishingService>();
        fishing.Set(file);
        var (player, connection) = NewPlayer();
        connection.Packets = [];
        var item = new ItemInstance { ItemId = 27450, Count = 1 };

        // on the map it is the copy that refuses, not the ground (the ground of the test map is open)
        var copy = _tick.World.MakeCopy("test_map", 10)!;
        _tick.World.Enter(player.Player.Id, copy, (50_000, 50_000), (60_000, 60_000));
        _tick.Tick(100);
        player.CopyPlace.Should().NotBeNull("in the copy");

        (await fishing.TryUseAsync(player, item)).Should().BeTrue();

        player.Campfire.Should().BeNull();
        item.Count.Should().Be(1, "the item is not used (it is refused before anything is spent)");
        connection.Packets.OfType<ChatOutcoming>().Should().Contain(c => c.Message == Texts.Angling.CampfireNoPlace.Format(Language.En));
    }

    [Fact]
    public void ARestartRuleWhoseTownIsOnAnotherMap_IsAWarp_NeverAPlacementOutsideTheMap()
    {
        ((FakeServer)_tick.Get<IServerBase>()).Port = 1;
        _tick.Get<Microsoft.Extensions.Options.IOptions<Pallasite.Game.Extensions.GameOptions>>().Value.Portals.WarpSeconds = 0;
        var (player, _) = NewPlayer();
        player.Die(); // it sets the rule of the death: the town is set after
        player.Restart = player.Restart with { Town = (-1_000, -1_000) };

        player.Dead.Should().BeTrue("set-up");
        player.Restart.Town.Should().Be((-1_000, -1_000));
        player.Revive(true);
        player.Dead.Should().BeFalse();
        _tick.Tick(100);

        // Move turns a point outside this map into a warp (here refused: no core serves a map there); it never places the player outside the map
        (player.PositionX, player.PositionY).Should().NotBe((-1_000, -1_000));
    }

    [Fact]
    public void AMapThatIsNotOpen_HasItsLevelForNobodyButStaff_AndTheTextIsTheMapsNotTheLevel()
    {
        var options = _tick.Get<Microsoft.Extensions.Options.IOptions<Pallasite.Game.Extensions.GameOptions>>().Value;
        options.Maps.Closed = ["metin2_map_beta"];
        options.Portals.MinLevel["metin2_map_beta"] = 255; // how a realm keeps a map shut: nobody has the level
        var (player, _) = NewPlayer();
        var (staff, _) = NewPlayer(staff: true);

        var why = player.WhyNotEnter("metin2_map_beta");
        why.Should().NotBeNull();
        why!.Value.Text.Should().Be(Texts.Travel.MapClosed, "the text of a closed map, not a level of 255");
        staff.WhyNotEnter("metin2_map_beta").Should().BeNull("staff may enter it: the level that keeps the others out does not hold them");
    }

    [Fact]
    public void ALoginOnTheBaseMapOfADungeon_GoesToItsExit_AndStaffStays()
    {
        Manager.Set([DungeonFile.Parse("cave.json", Good.Replace("\"entry\": {", "\"entry\": { \"map\": \"town\","))]);
        Manager.IsOnlyCopied("test_map").Should().BeTrue();

        var (player, _) = NewPlayer();
        (player.PositionX, player.PositionY).Should().Be((60_000, 60_000), "the exit of the dungeon, not the saved position");

        var (staff, _) = NewPlayer(staff: true);
        (staff.PositionX, staff.PositionY).Should().Be((40_000, 40_000), "staff walk where they want");
    }

    [Fact]
    public void AnyWarpToTheBaseMapOfADungeon_IsRefused_ForWhoIsNotStaff()
    {
        ((FakeServer)_tick.Get<IServerBase>()).Port = 1;
        Manager.Set([DungeonFile.Parse("cave.json", Good.Replace("\"entry\": {", "\"entry\": { \"map\": \"town\","))]);
        var (player, _) = NewPlayer();
        var (staff, _) = NewPlayer(staff: true);

        player.Teleport(70_000, 70_000);
        staff.Teleport(70_000, 70_000);
        _tick.Tick(100);

        player.WarpTo.Should().BeNull("the base map is only copied");
        staff.WarpTo.Should().Be((70_000, 70_000));

        // inside a copy it is the same: the exemption of who has a place is gone
        var (inside, _) = NewPlayer();
        var copy = _tick.World.MakeCopy("test_map", 99)!;
        _tick.World.Enter(inside.Player.Id, copy, (50_000, 50_000), (60_000, 60_000));
        inside.Teleport(70_000, 70_000);
        _tick.Tick(100);
        inside.WarpTo.Should().BeNull("a place in a copy does not open the base map");
    }

    [Fact]
    public void AnExitOnTheBaseMapOfADungeon_StopsTheStart()
    {
        // every name is the one map of the fixture: the base map is "base", the guard stands on "town", and the exit is on "base"
        var world = Substitute.For<Pallasite.API.Game.World.IWorld>();
        world.GetMapByName(Arg.Any<string>()).Returns(_ => _tick.World.GetMapByName("test_map"));
        Manager.Set([DungeonFile.Parse("cave.json", Good.Replace("\"id\": \"cave\", \"map\": \"test_map\"", "\"id\": \"cave\", \"map\": \"base\"")
            .Replace("\"entry\": {", "\"entry\": { \"map\": \"town\",").Replace("\"exit\": { \"map\": \"test_map\"", "\"exit\": { \"map\": \"base\""))]);

        var act = () => Validated(Manager, world);

        act.Should().Throw<FatalLoadException>().Which.Message.Should().Contain("dungeons/cave").And.Contain("base map");
    }

    [Fact]
    public void TheBaseMapOfADungeon_IsOnlyCopied_UnlessTheGuardStandsOnIt()
    {
        Manager.Set([DungeonFile.Parse("cave.json", Good.Replace("\"id\": \"cave\", \"map\": \"test_map\"", "\"id\": \"cave\", \"map\": \"cave_1\"")
            .Replace("\"entry\": {", "\"entry\": { \"map\": \"town\","))]);

        Manager.IsOnlyCopied("cave_1").Should().BeTrue();
        Manager.IsOnlyCopied("CAVE_1").Should().BeTrue("a map name has no case");
        Manager.IsOnlyCopied("town").Should().BeFalse("the guard's map is walked");

        Manager.Set([DungeonFile.Parse("cave.json", Good)]);
        Manager.IsOnlyCopied("test_map").Should().BeFalse("the party gathers on the map that is copied too");
    }

    [Fact]
    public void WhoFights_CannotLeaveByItsOwnWill_UnlessDeadOrTheWaitIsOver()
    {
        var (player, connection) = NewPlayer();
        var copy = _tick.World.MakeCopy("test_map", 9)!;
        _tick.World.Enter(player.Player.Id, copy, (50_000, 50_000), (60_000, 60_000));
        player.LeaveByWill(10).Should().BeTrue("there is a copy");
        connection.Closed.Should().BeTrue("no fight: it goes (the warp is refused here, which ends the session)");

        var (fighter, fightConnection) = NewPlayer();
        var other = _tick.World.MakeCopy("test_map", 10)!;
        _tick.World.Enter(fighter.Player.Id, other, (50_000, 50_000), (60_000, 60_000));
        fighter.NoteFight();
        var sent = fightConnection.Sent;

        fighter.LeaveByWill(10).Should().BeTrue();

        fightConnection.Closed.Should().BeFalse("it fights: it stays");
        fightConnection.Sent.Should().BeGreaterThan(sent, "and is told");
        fighter.InFight(10).Should().BeTrue();
        fighter.InFight(0).Should().BeFalse("0 turns the wait off");
        _tick.Tick(11_000);
        fighter.InFight(10).Should().BeFalse("the wait is over");
        NewPlayer().Player.LeaveByWill(10).Should().BeFalse("no copy, nothing to leave");
    }

    [Fact]
    public void ACharacterThatHasAPlaceInAnotherCopy_IsRefused()
    {
        var file = DungeonFile.Parse("cave.json", Good);
        Manager.Set([file]);
        var (placed, _) = NewPlayer();
        var other = _tick.World.MakeCopy("test_map", 5)!;
        _tick.World.Enter(placed.Player.Id, other, (50_000, 50_000), (60_000, 60_000));

        Manager.TryEnter(placed, file).Should().BeFalse("a place in another copy");
        _tick.World.Copies.Should().ContainSingle().Which.Should().BeSameAs(other);
    }

    [Fact]
    public void OnlyTheLeaderOfAParty_AndOnlyFromTheMapOfTheEntrance_OpensTheWay()
    {
        var file = DungeonFile.Parse("cave.json", Good);
        Manager.Set([file]);
        var (inCopy, _) = NewPlayer();
        var copy = _tick.World.MakeCopy("test_map", 6)!;
        inCopy.SpawnedOn = copy;

        Manager.TryEnter(inCopy, file).Should().BeFalse("the map of the entrance is the map of the world, not a copy of it");
        _tick.World.Copies.Should().ContainSingle();
    }

    [Fact]
    public void ThePlaceThatEndsWhereTheCharacterIsNot_TakesItsCopyPlaceAway_AndOnACopyItStaysUntilTheWarp()
    {
        var (away, _) = NewPlayer();
        var (inside, _) = NewPlayer();
        var copy = _tick.World.MakeCopy("test_map", 7)!;
        var other = _tick.World.MakeCopy("test_map", 8)!;
        _tick.World.Enter(away.Player.Id, copy, (50_000, 50_000), (60_000, 60_000));
        _tick.World.Enter(inside.Player.Id, other, (50_000, 50_000), (60_000, 60_000));
        inside.SpawnedOn = other; // as if it had come in
        away.CopyPlace.Should().NotBeNull();

        _tick.World.RemovePlace(away.Player.Id);
        _tick.World.RemovePlace(inside.Player.Id);

        away.CopyPlace.Should().BeNull("it is not on that copy: its saves write where it is");
        inside.CopyPlace.Should().NotBeNull("on the copy it keeps writing the exit until its warp sets the destination");
    }

    private (PlayerEntity Leader, PlayerEntity Member, Pallasite.Game.Quest.InternalQuest Ask) Party()
    {
        var options = _tick.Get<Microsoft.Extensions.Options.IOptions<GameOptions>>().Value.Dungeons;
        options.EntryEverySeconds = 0;
        var (leader, _) = NewPlayer();
        var (member, _) = NewPlayer();
        var party = new Pallasite.API.Game.Party.PartyData
        {
            LeaderId = leader.Player.Id,
            Members = [new(leader.Player.Id, leader.Name), new(member.Player.Id, member.Name)]
        };
        leader.SetParty(party);
        member.SetParty(party);
        (member.PositionX, member.PositionY) = (leader.PositionX, leader.PositionY);
        var ask = new Pallasite.Game.Quest.InternalQuest(new Pallasite.API.Core.Models.QuestState(), member);
        member.Quests[typeof(Pallasite.Game.Quest.InternalQuest).FullName!] = ask;
        return (leader, member, ask);
    }

    // DG-10: this was not tested by name; the code was right when the test was written
    [Fact]
    public void AnAddress_IsOneWhetherItIsIpv4OrTheSameMappedToIpv6_AndNoAddressIsNoLimit()
    {
        var plain = System.Net.IPAddress.Parse("203.0.113.9");
        DungeonManager.AddressOf(plain).Should().Be(DungeonManager.AddressOf(plain.MapToIPv6()));
        DungeonManager.AddressOf(plain).Should().NotBe(DungeonManager.AddressOf(System.Net.IPAddress.Parse("203.0.113.10")));
        DungeonManager.AddressOf(null).Should().BeNull();
    }

    [Fact]
    public void AMemberTooFarFromTheLeader_StopsTheParty_AndNothingIsMade()
    {
        var file = DungeonFile.Parse("cave.json", Good);
        var (leader, member, _) = Party();
        member.PositionX = leader.PositionX + DungeonManager.MemberRange + 100;

        Mine.TryEnter(leader, file).Should().BeFalse();

        member.CurrentQuest.Should().BeNull("nobody is asked");
        _tick.World.Copies.Should().BeEmpty();
    }

    [Fact]
    public void AParty_IsAsked_AndGoesInWhenEverybodySaidYes_NothingIsMadeBefore()
    {
        var file = DungeonFile.Parse("cave.json", Good);
        var (leader, member, ask) = Party();

        Mine.TryEnter(leader, file).Should().BeTrue();
        member.CurrentQuest.Should().BeSameAs(ask, "the member is asked");
        _tick.World.Copies.Should().BeEmpty("no copy while the answers are open");
        Mine.Update(_tick.NextContext(1_000));
        _tick.World.Copies.Should().BeEmpty();

        ask.Answer(0).Should().BeTrue();
        member.CurrentQuest.Should().BeNull("the dialogue is no window at the entry");
        Mine.Update(_tick.NextContext(100));

        _tick.World.Copies.Should().ContainSingle();
    }

    [Fact]
    public void ARefusal_CancelsForTheParty_AndTheLeaderWaitsBeforeAskingAgain()
    {
        var file = DungeonFile.Parse("cave.json", Good);
        var (leader, member, ask) = Party();
        Mine.TryEnter(leader, file).Should().BeTrue();

        ask.Answer(1).Should().BeTrue();
        Mine.Update(_tick.NextContext(100));

        _tick.World.Copies.Should().BeEmpty();
        member.CurrentQuest.Should().BeNull();
        Mine.TryEnter(leader, file).Should().BeFalse("30 seconds after a refusal");
        _tick.World.Copies.Should().BeEmpty();
        Mine.Update(_tick.NextContext(31_000));
        Mine.TryEnter(leader, file).Should().BeTrue("asked again after the wait");
    }

    [Fact]
    public void NoAnswerInTime_CancelsTheEntry_AndClosesTheQuestion_AndTheLeaderWaitsToAskAgain()
    {
        var file = DungeonFile.Parse("cave.json", Good);
        var (leader, member, _) = Party();
        Mine.TryEnter(leader, file).Should().BeTrue();

        Mine.Update(_tick.NextContext(19_000));
        member.CurrentQuest.Should().NotBeNull();
        Mine.Update(_tick.NextContext(2_000));

        member.CurrentQuest.Should().BeNull();
        _tick.World.Copies.Should().BeEmpty();
        Mine.TryEnter(leader, file).Should().BeFalse("a silence costs the same wait as a no: no window for every member again at once");
        Mine.Update(_tick.NextContext(31_000));
        Mine.TryEnter(leader, file).Should().BeTrue("after the wait");
    }

    [Fact]
    public void ADuelThatBeginsWhileTheQuestionIsOpen_StopsTheEntryAtTheSecondCheck()
    {
        var file = DungeonFile.Parse("cave.json", Good);
        var (leader, member, ask) = Party();
        var (other, _) = NewPlayer();
        (other.PositionX, other.PositionY) = (leader.PositionX, leader.PositionY);
        Mine.TryEnter(leader, file).Should().BeTrue("the first check passes: the question is asked");
        ask.Answer(0);

        var pvp = _tick.Get<PvpManager>();
        pvp.Request(member, other); // a duel begins while the question was open
        pvp.Request(other, member);
        pvp.IsDueling(member).Should().BeTrue("the set-up is a duel");
        Mine.Update(_tick.NextContext(100));

        _tick.World.Copies.Should().BeEmpty("the second check, with the answers in, found the duel");
    }

    [Fact]
    public void AMemberWhoLeavesTheParty_StopsTheEntry()
    {
        var file = DungeonFile.Parse("cave.json", Good);
        var (leader, member, ask) = Party();
        Mine.TryEnter(leader, file).Should().BeTrue();
        ask.Answer(0);

        member.SetParty(null);
        Mine.Update(_tick.NextContext(100));

        _tick.World.Copies.Should().BeEmpty();
        Mine.TryEnter(leader, file).Should().BeFalse("a cancel is a question that ended without an entry: the same wait");
    }

    [Fact]
    public void AMemberWhoJoinsWhileTheQuestionIsOpen_WasNotAsked_SoNobodyEnters()
    {
        var file = DungeonFile.Parse("cave.json", Good);
        var (leader, member, ask) = Party();
        var (late, _) = NewPlayer();
        (late.PositionX, late.PositionY) = (leader.PositionX, leader.PositionY);
        Mine.TryEnter(leader, file).Should().BeTrue();

        var party = leader.Party!;
        party.Members = [.. party.Members, new(late.Player.Id, late.Name)];
        late.SetParty(party);
        ask.Answer(0);
        Mine.Update(_tick.NextContext(100));

        _tick.World.Copies.Should().BeEmpty("the new member was not asked");
    }

    // the travel question of a portal and of the teleporter, asked of every member: a duel, an enemy of a war in sight, a travel just made,
    // a hit a second ago. A war alone does not refuse
    [Fact]
    public void ALeaderHitASecondAgo_IsRefused_LikeAtTheTeleporter()
    {
        var file = DungeonFile.Parse("cave.json", Good);
        var (leader, _) = NewPlayer();
        leader.NoteFight();

        Mine.TryEnter(leader, file).Should().BeFalse();

        _tick.World.Copies.Should().BeEmpty();
    }

    [Fact]
    public void ALeaderWhoJustTravelled_WaitsTheTimeBetweenTwoTravels()
    {
        var file = DungeonFile.Parse("cave.json", Good);
        Portals.WarpSeconds = 5;
        var (leader, _) = NewPlayer();
        leader.EnterAt(null);

        Mine.TryEnter(leader, file).Should().BeFalse();
        _tick.World.Copies.Should().BeEmpty();
    }

    [Fact]
    public void AMemberInADuel_StopsTheParty()
    {
        var file = DungeonFile.Parse("cave.json", Good);
        var (leader, other) = (NewPlayer().Player, NewPlayer().Player);
        var pvp = _tick.Get<PvpManager>();
        pvp.Request(leader, other);
        pvp.Request(other, leader);
        pvp.IsDueling(leader).Should().BeTrue("the set-up is a duel");

        Mine.TryEnter(leader, file).Should().BeFalse();
        _tick.World.Copies.Should().BeEmpty();
    }

    [Fact]
    public void AnEnemyOfARunningWarInSight_Refuses_ButAWarAloneDoesNot()
    {
        var file = DungeonFile.Parse("cave.json", Good);
        var (leader, enemy) = (NewPlayer().Player, NewPlayer().Player);
        leader.Player.GuildId = 1;
        enemy.Player.GuildId = 2;
        var wars = Substitute.For<Pallasite.Game.GuildWars.IGuildWarRules>();
        typeof(PvpManager).GetField("_wars", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.SetValue(_tick.Get<PvpManager>(), wars);
        wars.AreEnemies(leader, enemy).Returns(true);
        wars.InWar(leader).Returns(true);
        _tick.Tick();

        Mine.TryEnter(leader, file).Should().BeFalse("the enemy is in sight");
        _tick.World.Copies.Should().BeEmpty();

        wars.AreEnemies(leader, enemy).Returns(false); // the war goes on, but nobody of it is near
        Mine.TryEnter(leader, file).Should().BeTrue("a war alone does not refuse");
    }

    // ---- one cave, a guard in each kingdom: one file for each, one count of the day's prizes ----

    private const string Prized = """
        { "id": "{ID}", "map": "test_map", "name": { "pt": "Gruta", "en": "Cave" },
          "entry": { "npc": {NPC}, "minLevel": 5, "maxLevel": 50, "minPlayers": 1, "maxPlayers": 4, "x": 500, "y": 500 },
          "exit": { "map": "test_map", "x": {EXIT}, "y": {EXIT} },
          "timeLimitSeconds": 600,
          "phases": [ { "at": { "x": 500, "y": 500 }, "spawn": [ { "monster": 42, "x": 500, "y": 500 } ], "until": { "killed": "all" } } ],
          "prize": { "perDay": {PERDAY}, "yang": 10{COUNTS} } }
        """;

    private static string PrizedFile(string id, uint npc, int exit, int perDay = 1, string? countsAs = null) =>
        Prized.Replace("{ID}", id).Replace("{NPC}", npc.ToString(System.Globalization.CultureInfo.InvariantCulture))
            .Replace("{EXIT}", exit.ToString(System.Globalization.CultureInfo.InvariantCulture))
            .Replace("{PERDAY}", perDay.ToString(System.Globalization.CultureInfo.InvariantCulture))
            .Replace("{COUNTS}", countsAs is null ? "" : $", \"countsAs\": \"{countsAs}\"");

    [Fact]
    public void TheFilesOfOneCave_ShareTheCountOfThePrizes_AndAnOldFileCountsByItsId()
    {
        var one = DungeonFile.Parse("a.json", PrizedFile("cave_chunjo", 9001, 600, countsAs: "cave"));
        var two = DungeonFile.Parse("b.json", PrizedFile("cave_jinno", 9002, 700, countsAs: "cave"));
        var old = DungeonFile.Parse("c.json", PrizedFile("other", 9003, 800));

        one.Prize!.CountKey(one.Id).Should().Be("cave");
        two.Prize!.CountKey(two.Id).Should().Be("cave", "the same count in both");
        old.Prize!.CountKey(old.Id).Should().Be("other", "a file with no name for it counts by its id, as before");
    }

    [Fact]
    public void TheFilesThatShareACount_AskTheSameNumberAPrizesADay_AndTheOtherIsLeftOut()
    {
        var report = new Pallasite.Game.Content.ContentReport();
        var good = DungeonCheck.Run(
        [
            ("a.json", System.Text.Encoding.UTF8.GetBytes(PrizedFile("cave_chunjo", 9001, 600, 1, "cave"))),
            ("b.json", System.Text.Encoding.UTF8.GetBytes(PrizedFile("cave_jinno", 9002, 700, 1, "cave"))),
            ("c.json", System.Text.Encoding.UTF8.GetBytes(PrizedFile("cave_shinsoo", 9003, 800, 2, "cave"))),
        ], new DungeonLimits(), report);

        good.Select(g => g.File.Id).Should().Equal("cave_chunjo", "cave_jinno");
        report.Faults.Should().Contain(f => f.File == "c.json" && f.Message.Contains("cave", StringComparison.Ordinal));
    }

    [Fact]
    public void AParty_GoesOutWhereItCameIn_ByTheGuardItUsed()
    {
        var chunjo = DungeonFile.Parse("a.json", PrizedFile("cave_chunjo", 9001, 600, countsAs: "cave"));
        var jinno = DungeonFile.Parse("b.json", PrizedFile("cave_jinno", 9002, 700, countsAs: "cave"));
        var (first, _) = NewPlayer();
        var (second, _) = NewPlayer();
        var options = _tick.Get<Microsoft.Extensions.Options.IOptions<GameOptions>>().Value.Dungeons;
        options.EntryEverySeconds = 0;
        ((FakeServer)_tick.Get<IServerBase>()).Port = 1; // somebody serves the destination of a warp: the places stay

        Mine.TryEnter(first, chunjo).Should().BeTrue();
        Mine.TryEnter(second, jinno).Should().BeTrue();

        var exitMap = (Pallasite.Game.World.Map)_tick.World.GetMapByName("test_map")!;
        _tick.World.PlaceOf(first.Player.Id)!.Exit.Should().Be(DungeonManager.Corner(exitMap, 600, 600), "out where the first one came in");
        _tick.World.PlaceOf(second.Player.Id)!.Exit.Should().Be(DungeonManager.Corner(exitMap, 700, 700), "and the second, by his own guard");
    }

    [Theory]
    [InlineData("Cave")]
    [InlineData("two words")]
    [InlineData("a_name_that_is_longer_than_28_chars")]
    [InlineData("")]
    public void ACountName_ThatCannotBeAFlag_IsAFault_WithTheRuleOfTheId(string name)
    {
        var report = new Pallasite.Game.Content.ContentReport();
        var good = DungeonCheck.Run([("a.json", System.Text.Encoding.UTF8.GetBytes(PrizedFile("cave_chunjo", 9001, 600, 1, name)))], new DungeonLimits(), report);

        good.Should().BeEmpty();
        report.Faults.Should().Contain(f => f.Pointer == "/prize/countsAs");
    }

    [Fact]
    public void ACountName_OfTheSizeOfAnId_IsGood()
    {
        var report = new Pallasite.Game.Content.ContentReport();
        var good = DungeonCheck.Run([("a.json", System.Text.Encoding.UTF8.GetBytes(PrizedFile("cave_chunjo", 9001, 600, 1, "cave.all_kingdoms_28_chars_x")))], new DungeonLimits(), report);

        good.Should().ContainSingle();
    }

    [Fact]
    public void Spread_OnAMapThatIsNotInThisProcess_ReturnsThePointItself()
    {
        DungeonManager.Spread(null, (1000, 2000), 3).Should().Be((1000, 2000));
        DungeonManager.Spread(NSubstitute.Substitute.For<Pallasite.API.Game.World.IMap>(), (1000, 2000), 1).Should().Be((1000, 2000));
    }

    [Fact]
    public void Spread_DoesNotPutAMemberBehindAThinWall()
    {
        var wallAt = int.MaxValue;
        using var world = new TickWorld(0, 0, ground: c => c.X >= wallAt && c.X < wallAt + 20 ? EMapAttributes.BLOCK : EMapAttributes.NONE);
        var copy = world.World.MakeCopy("test_map", 1)!;
        var point = DungeonManager.Corner(copy, 500, 500);
        DungeonManager.Spread(copy, point, 1).Should().Be((point.X + 100, point.Y), "with no wall, the first place beside him");

        wallAt = point.X + 40; // a wall between the point and the place beside it, not on either
        var at = DungeonManager.Spread(copy, point, 1);

        at.Should().NotBe((point.X + 100, point.Y), "the place behind the wall is not taken, though the ground there is free");
    }
}
