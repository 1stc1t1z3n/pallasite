using Game.Tests.Extensions;
using System.Net;
using AwesomeAssertions;
using Core.Persistence;
using Pallasite.Game.Persistence;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Pallasite;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Core.Timekeeping;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Monsters;
using Pallasite.API.Game.Types.Players;
using Pallasite.API.Game.World;
using Pallasite.API.Packets;
using Pallasite.Extensions;
using Pallasite.Game;
using Pallasite.Game.Extensions;
using Pallasite.Game.Services;
using Pallasite.Game.World;
using Pallasite.Game.World.Entities;
using Pallasite.Core.Event;

namespace Game.Tests;

public class WorldTests : IAsyncLifetime
{
    private const uint REMOTE_X = 1024 * Map.MAP_UNIT; // a map of another core, which has not registered it

    private World _world = null!;
    private PlayerEntity _playerEntity = null!;
    private readonly FakeTimeProvider _timeProvider = new();
    private readonly ServerClock _clock;
    private readonly GameServer _gameServer;
    private readonly ServiceProvider _services;
    private static readonly string[] returnThis = ["maps:test_map"];

    public WorldTests()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { { "Hosting:IpAddress", "0.0.0.0" } })
            .Build();
        _services = new ServiceCollection()
            .AddLogging()
            .AddSingleton<IConfiguration>(_ => config)
            .AddCoreServices(config)
            .AddGameServices()
            .AddSingleton(Substitute.For<IServerBase>())
            .AddSingleton(Substitute.For<IGameServer>())
            .AddSingleton(Substitute.For<IHostEnvironment>())
            .Configure<DatabaseOptions>(HostingOptions.MODE_GAME, opts =>
            {
                opts.ConnectionString = "Server:abc;";
                opts.Provider = DatabaseProvider.MYSQL;
            })
            .Replace(new ServiceDescriptor(typeof(IAtlasProvider), provider =>
            {
                var mock = Substitute.For<IAtlasProvider>();
                mock.GetAsync(Arg.Any<IWorld>()).Returns(info =>
                [
                    new Map(provider.GetRequiredService<IMonsterManager>(),
                        provider.GetRequiredService<IAnimationManager>(),
                        provider.GetRequiredService<ICacheManager>(), info.Arg<IWorld>()!,
                        provider.GetRequiredService<ILogger<Map>>(),
                        provider.GetRequiredService<ISpawnPointProvider>(),
                        provider.GetRequiredService<IMapAttributeProvider>(),
                        provider.GetRequiredService<IDropProvider>(),
                        provider.GetRequiredService<IServerBase>(),
                        "test_map", new Coordinates(), 1024, 1024, null, provider),
                    new RemoteMap(info.Arg<IWorld>()!, "remote_map", new Coordinates(REMOTE_X, 0), 1, 1)
                ]);
                return mock;
            }, ServiceLifetime.Singleton))
            .Replace(new ServiceDescriptor(typeof(ICacheManager), _ =>
            {
                var mock = Substitute.For<ICacheManager>();
                mock.KeysAsync("maps:*").Returns(returnThis);
                mock.KeysAsync("ch1:maps:*").Returns([]);
                mock.SetIfAbsentAsync(Arg.Any<string>(), Arg.Any<object>(), Arg.Any<TimeSpan>()).Returns(true); // the claim of a map
                mock.Shared.KeysAsync(Arg.Any<string>()).Returns([]);
                mock.Subscribe().Returns(Substitute.For<IRedisSubscriber>());
                return mock;
            }, ServiceLifetime.Singleton))
            .Replace(new ServiceDescriptor(typeof(IGameFlagRepository), _ => // no database here: the table is read from this stand-in, empty
            {
                var flags = Substitute.For<IGameFlagRepository>();
                flags.GetAllAsync(Arg.Any<CancellationToken>()).Returns(new Dictionary<string, long>());
                return flags;
            }, ServiceLifetime.Scoped))
            .Replace(new ServiceDescriptor(typeof(ICommandManager), null,
                (_, _) => Substitute.For<ICommandManager, ILoadable>(), ServiceLifetime.Singleton))
            .Replace(new ServiceDescriptor(typeof(INpcShopProvider), null, (_, _) =>
            {
                var npcShopProvider = Substitute.For<INpcShopProvider, ILoadable>();
                npcShopProvider.Shops.Returns([]);
                return npcShopProvider;
            }, ServiceLifetime.Singleton))
            .Replace(new ServiceDescriptor(typeof(ISpawnPointProvider), _ =>
            {
                var mock = Substitute.For<ISpawnPointProvider>();
                mock.GetSpawnPointsForMapAsync("test_map").Returns([
                        .. Enumerable
                            .Range(0, 1)
                            .Select(_ =>
                                new SpawnPoint
                                {
                                    Chance = 100,
                                    Type = ESpawnPointType.MONSTER,
                                    Monster = 42,
                                    X = 1,
                                    Y = 1,
                                    RangeX = 0,
                                    RangeY = 0
                                }
                            )
                    ]
                );
                return mock;
            }, ServiceLifetime.Singleton))
            .Replace(new ServiceDescriptor(typeof(IJobManager), _ =>
            {
                var mock = Substitute.For<IJobManager, ILoadable>();
                mock.Get(EPlayerClassGendered.NINJA_FEMALE).Returns(new Job());
                return mock;
            }, ServiceLifetime.Singleton))
            .Replace(new ServiceDescriptor(typeof(IMonsterManager), _ =>
            {
                var mock = Substitute.For<IMonsterManager, ILoadable>();
                mock.GetMonster(42).Returns(new MonsterData { Type = (byte)EEntityType.MONSTER });
                mock.GetMonsters().Returns([
                    new MonsterData { Type = (byte)EEntityType.MONSTER }
                ]);
                return mock;
            }, ServiceLifetime.Singleton))
            .Replace(new ServiceDescriptor(typeof(TimeProvider), _ => _timeProvider, ServiceLifetime.Singleton))
            .AddSingleton(Substitute.For<IFileProvider>())
            .AddSingleton<EventSystem>()
            .BuildServiceProvider();
        _clock = _services.GetRequiredService<ServerClock>();
        var server = _services.GetRequiredService<IServerBase>();
        server.Clock.Returns(_clock);
        _world = ActivatorUtilities.CreateInstance<World>(_services);
        _gameServer =
            ActivatorUtilities.CreateInstance<GameServer>(_services); // for setting the singleton GameServer.Instance
    }

    public async ValueTask InitializeAsync()
    {
        await Task.WhenAll(_services.GetServices<ILoadable>().Select(x => x.LoadAsync()));
        await _world.InitAsync();

        var conn = Substitute.For<IGameConnection>();
        conn.BoundIpAddress.Returns(IPAddress.Loopback);
        conn.Server.Returns(_gameServer);
        var playerData = new PlayerData
        {
            Name = "TestPlayer", PlayerClass = EPlayerClassGendered.NINJA_FEMALE, PositionX = 1, PositionY = 1
        };
        _playerEntity = ActivatorUtilities.CreateInstance<PlayerEntity>(_services, _world, playerData, conn);
        _world.SpawnEntity(_playerEntity);
        _world.Update(Tick(0.2)); // spawn all entities
    }

    public async ValueTask DisposeAsync()
    {
        _playerEntity.Dispose();
        _gameServer.Dispose();
        await _services.DisposeDrainedAsync();
    }

    [Fact]
    public void World_Update()
    {
        _world.Update(Tick(0.2));
        Assert.True(true);
    }

    [Fact]
    public void Player_Update()
    {
        _playerEntity.Update(Tick(1));
        Assert.True(true);
    }

    [Fact]
    public async Task SpawnEntity_ConcurrentEnterGame_KeepsEveryPlayerWithAUniqueVidAsync()
    {
        // S1-53: EnterGameHandler runs on each connection's thread, so two logins at once wrote World._players (a
        // plain Dictionary) together and GenerateVid's ++_vid could hand out the same VID twice
        const int perThread = 1000;
        var ct = TestContext.Current.CancellationToken;
        await _world.LoadAsync(ct); // this World isn't the DI singleton, so no ILoadable placed test_map on the grid
        var conn = Substitute.For<IGameConnection>();
        conn.BoundIpAddress.Returns(IPAddress.Loopback);
        conn.Server.Returns(_gameServer);
        using var start = new Barrier(2);

        var players = await Task.WhenAll(Enumerable.Range(0, 2).Select(t => Task.Run(() =>
        {
            var spawned = new List<PlayerEntity>(perThread);
            start.SignalAndWait(ct);
            for (var i = 0; i < perThread; i++)
            {
                var data = new PlayerData
                {
                    Name = $"P{t}_{i}", PlayerClass = EPlayerClassGendered.NINJA_FEMALE, PositionX = 1, PositionY = 1
                };
                var player = ActivatorUtilities.CreateInstance<PlayerEntity>(_services, _world, data, conn);
                _world.SpawnEntity(player); // what EnterGameHandler does after the vid is taken in the constructor
                spawned.Add(player);
            }

            return spawned;
        }, ct)));

        var all = players.SelectMany(x => x).ToList();
        all.Select(x => x.Vid).Should().OnlyHaveUniqueItems();
        _world.GetPlayers().Should().HaveCount(2 * perThread, "no login is lost");
        foreach (var player in all) _world.GetPlayer(player.Name).Should().BeSameAs(player);
        foreach (var player in all) player.Dispose();
    }

    [Fact]
    public async Task SpawnEntity_SameCharacterTwice_RefusesTheSecondAsync()
    {
        // S1-64: the second entity replaced the first in World._players and left it on the map as a ghost
        await _world.LoadAsync(TestContext.Current.CancellationToken); // places test_map on the grid
        _world.SpawnEntity(_playerEntity);
        _world.Update(Tick(0.2));
        var conn = Substitute.For<IGameConnection>();
        conn.BoundIpAddress.Returns(IPAddress.Loopback);
        conn.Server.Returns(_gameServer);
        using var second = ActivatorUtilities.CreateInstance<PlayerEntity>(_services, _world, new PlayerData
        {
            Name = "TestPlayer", PlayerClass = EPlayerClassGendered.NINJA_FEMALE, PositionX = 1, PositionY = 1
        }, conn);

        _world.SpawnEntity(second);
        _world.Update(Tick(0.2));

        _world.GetPlayer("TestPlayer").Should().BeSameAs(_playerEntity);
        _playerEntity.Map!.Entities.OfType<IPlayerEntity>().Should().ContainSingle().Which.Should()
            .BeSameAs(_playerEntity);
        conn.ReceivedWithAnyArgs(1).Close();
        _playerEntity.Connection.DidNotReceiveWithAnyArgs().Close();
    }

    [Fact]
    public async Task ARemoteMapWithNoHostYet_IsRefused_AndThePlayerIsToldAsync()
    {
        // S1-144: GetMapHost threw, out of the command or quest that warped, and out of a login that lists a character there
        await _world.LoadAsync(TestContext.Current.CancellationToken); // places the maps on the grid

        _world.GetMapHost((int)REMOTE_X + 100, 100).Port.Should().Be(0);

        _playerEntity.Teleport((int)REMOTE_X + 100, 100);
        _playerEntity.WarpTo.Should().BeNull();
        _playerEntity.Connection.Received(1).Send(Arg.Is<ChatOutcoming>(c => c.MessageType == ChatMessageType.INFO));
        _playerEntity.Connection.DidNotReceive().Send(Arg.Any<Warp>());
    }

    [Fact]
    public async Task AMonsterMadeForAMapOffTheGrid_EntersThatMap_NotTheOneAtItsCoordinatesAsync()
    {
        await _world.LoadAsync(TestContext.Current.CancellationToken); // test_map is on the grid at 0,0
        var copy = Substitute.For<IMap>();
        copy.World.Returns(_world);
        copy.Name.Returns("copy");
        copy.Position.Returns(new Coordinates(0, 0));
        var onTheGrid = _world.GetMapAt(1, 1)!;
        var before = onTheGrid.Entities.Count;
        var monster = new MonsterEntity(_services.GetRequiredService<IMonsterManager>(),
            _services.GetRequiredService<IDropProvider>(), _services.GetRequiredService<IAnimationManager>(), _services,
            copy, Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance, 42, 1, 1);

        _world.SpawnEntity(monster);

        copy.Received(1).SpawnEntity(monster);
        onTheGrid.Entities.Count.Should().Be(before, "the original at the same coordinates does not change");
    }

    [Fact]
    public void AMapThatNeverRanInitializeAsync_AddsNoGauge()
    {
        var gauges = new List<string>();
        using var listener = new System.Diagnostics.Metrics.MeterListener();
        listener.InstrumentPublished = (instrument, _) =>
        {
            if (instrument.Name.StartsWith("Map:never_run:", StringComparison.Ordinal)) gauges.Add(instrument.Name);
        };
        listener.Start();

        _ = new Map(_services.GetRequiredService<IMonsterManager>(), _services.GetRequiredService<IAnimationManager>(),
            _services.GetRequiredService<ICacheManager>(), _world, _services.GetRequiredService<ILogger<Map>>(),
            _services.GetRequiredService<ISpawnPointProvider>(), _services.GetRequiredService<IMapAttributeProvider>(),
            _services.GetRequiredService<IDropProvider>(), _services.GetRequiredService<IServerBase>(), "never_run",
            new Coordinates(), 1, 1, null, _services);

        gauges.Should().BeEmpty();
    }

    private MonsterEntity MonsterOn(IMap map, int x = 1, int y = 1) =>
        new(_services.GetRequiredService<IMonsterManager>(), _services.GetRequiredService<IDropProvider>(),
            _services.GetRequiredService<IAnimationManager>(), _services, map,
            Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance, 42, x, y);

    private PlayerEntity PlayerOn(string name)
    {
        var conn = Substitute.For<IGameConnection>();
        conn.BoundIpAddress.Returns(IPAddress.Loopback);
        conn.Server.Returns(_gameServer);
        var data = new PlayerData { Name = name, PlayerClass = EPlayerClassGendered.NINJA_FEMALE, PositionX = 1, PositionY = 1 };
        return ActivatorUtilities.CreateInstance<PlayerEntity>(_services, _world, data, conn);
    }

    [Fact]
    public async Task TwoCopiesAndTheOriginal_AtTheSamePoint_EachPlayerSeesOnlyHisMonsterAsync()
    {
        await _world.LoadAsync(TestContext.Current.CancellationToken);
        var original = (Map)_world.GetMapByName("test_map")!;
        var a = _world.MakeCopy("test_map")!;
        var b = _world.MakeCopy("test_map")!;
        var (pa, pb, po) = (PlayerOn("A"), PlayerOn("B"), PlayerOn("O"));
        var (ma, mb, mo) = (MonsterOn(a), MonsterOn(b), MonsterOn(original));

        foreach (var (map, entity) in new (Map, IEntity)[] { (a, pa), (a, ma), (b, pb), (b, mb), (original, po), (original, mo) })
            map.SpawnEntity(entity);
        _world.Update(Tick(0.2));

        pa.NearbyEntities.Should().Contain(ma).And.NotContain(mb).And.NotContain(mo);
        pb.NearbyEntities.Should().Contain(mb).And.NotContain(ma).And.NotContain(mo);
        po.NearbyEntities.Should().Contain(mo).And.NotContain(ma).And.NotContain(mb);
        (pa.Map, pb.Map).Should().Be((a, b));
        a.Number.Should().NotBe(b.Number);
        _world.GetMapAt(1, 1).Should().BeSameAs(original, "a copy is not on the grid");
        _world.GetMapByName("test_map").Should().BeSameAs(original);
        foreach (var p in new[] { pa, pb, po }) p.Dispose();
    }

    [Fact]
    public async Task MakingACopy_ReadsNothingAndAddsNoGauge_AndSharesTheTerrainAsync()
    {
        var attributes = Substitute.For<IMapAttributeSet>();
        attributes.GetAttributesAt(Arg.Any<Coordinates>()).Returns(EMapAttributes.BLOCK);
        var provider = Substitute.For<IMapAttributeProvider>();
        provider.GetAttributesAsync(Arg.Any<string>(), Arg.Any<Coordinates>(), Arg.Any<uint>(), Arg.Any<uint>(), Arg.Any<CancellationToken>()).Returns(attributes);
        var spawns = Substitute.For<ISpawnPointProvider>();
        spawns.GetSpawnPointsForMapAsync(Arg.Any<string>()).Returns([]);
        var cache = Substitute.For<ICacheManager>();
        var original = new Map(_services.GetRequiredService<IMonsterManager>(), _services.GetRequiredService<IAnimationManager>(), cache,
            _world, _services.GetRequiredService<ILogger<Map>>(), spawns, provider, _services.GetRequiredService<IDropProvider>(),
            _services.GetRequiredService<IServerBase>(), "gauge_map", new Coordinates(), 1, 1, null, _services);
        await original.InitializeAsync(); // no token
        provider.ClearReceivedCalls();
        spawns.ClearReceivedCalls();
        cache.ClearReceivedCalls();
        var gauges = new List<string>();
        using var listener = new System.Diagnostics.Metrics.MeterListener();
        listener.InstrumentPublished = (instrument, _) =>
        {
            if (instrument.Name.StartsWith("Map:gauge_map:", StringComparison.Ordinal)) gauges.Add(instrument.Name);
        };
        listener.Start();
        var known = gauges.Count; // the gauge of the original, found when the listener starts

        var copy = Map.CopyOf(original, 1);

        provider.ReceivedCalls().Should().BeEmpty();
        spawns.ReceivedCalls().Should().BeEmpty();
        cache.ReceivedCalls().Should().BeEmpty();
        gauges.Should().HaveCount(known, "a gauge is never removed, so a copy brings none");
        copy.IsAttr(new Coordinates(5, 5), EMapAttributes.BLOCK).Should().BeTrue("blocked ground is blocked in it");
        (copy.Name, copy.Position, copy.Width, copy.Height, copy.IsCopy).Should().Be(("gauge_map", original.Position, 1u, 1u, true));
        copy.TownCoordinates.Should().BeNull();
    }

    [Fact]
    public async Task ClosingACopy_WithMonstersAndItemsOnTheGround_LeavesNoEntityAndNoEvent_InTheSameTickAsync()
    {
        await _world.LoadAsync(TestContext.Current.CancellationToken);
        var events = _services.GetRequiredService<EventSystem>();
        _world.Update(Tick(0.2));
        var eventsBefore = events.Count;
        var copy = _world.MakeCopy("test_map")!;
        for (var i = 0; i < 20; i++) copy.SpawnEntity(MonsterOn(copy, i, i));
        for (var i = 0; i < 5; i++)
            copy.AddGroundItem(new ItemInstance { ItemId = 1, Count = 1 }, 10 + i, 10, lifetime: TimeSpan.FromMinutes(5));
        _world.Update(Tick(0.2));
        copy.Entities.Count.Should().Be(25);
        events.Count.Should().BeGreaterThan(eventsBefore, "the items on the ground have timers");

        copy.Closing = true; // asked meanwhile
        _world.Update(Tick(0.2));

        copy.Entities.Should().BeEmpty();
        _world.Copies.Should().BeEmpty("gone at the end of the tick");
        events.Count.Should().Be(eventsBefore);
        copy.SpawnEntity(MonsterOn(copy)); // a closing copy takes nothing
        _world.Update(Tick(0.2));
        copy.Entities.Should().BeEmpty();
    }

    [Fact]
    public async Task ClosingACopy_WithABurningMonster_LeavesNoEntityAndNoEventAsync()
    {
        await _world.LoadAsync(TestContext.Current.CancellationToken);
        var events = _services.GetRequiredService<EventSystem>();
        _world.Update(Tick(0.2));
        var eventsBefore = events.Count;
        var copy = _world.MakeCopy("test_map")!;
        var monster = MonsterOn(copy);
        copy.SpawnEntity(monster);
        _world.Update(Tick(0.2));
        monster.StartDamageOverTime(Pallasite.API.Game.Types.Combat.EDamageType.FIRE, monster, 1, 100, TimeSpan.FromSeconds(1)).Should().BeTrue();
        monster.IsBurning.Should().BeTrue();

        copy.Closing = true;
        _world.Update(Tick(0.2));

        copy.Entities.Should().BeEmpty();
        _world.Copies.Should().BeEmpty();
        events.Count.Should().Be(eventsBefore);
    }

    [Fact]
    public async Task ClosingACopy_AskedDuringItsOwnUpdate_RaisesNothing_AndIsGoneAtTheEndOfTheTickAsync()
    {
        await _world.LoadAsync(TestContext.Current.CancellationToken);
        var copy = _world.MakeCopy("test_map")!;
        var asker = Substitute.For<IEntity>();
        asker.Vid.Returns(777u);
        asker.Type.Returns(EEntityType.MONSTER);
        asker.PositionX.Returns(5);
        asker.PositionY.Returns(5);
        asker.When(e => e.Update(Arg.Any<TickContext>())).Do(_ => copy.Closing = true);
        copy.SpawnEntity(asker);
        copy.SpawnEntity(MonsterOn(copy));

        var tick = () => _world.Update(Tick(0.2)); // the asker enters in this one, and asks in its update
        tick.Should().NotThrow();

        copy.Entities.Should().BeEmpty();
        _world.Copies.Should().BeEmpty("gone at the end of the tick");
    }

    [Fact]
    public async Task DungeonsAndTheArena_HaveTheirOwnCapsOfCopiesAsync()
    {
        await _world.LoadAsync(TestContext.Current.CancellationToken);
        var options = _services.GetRequiredService<IOptions<GameOptions>>().Value.Dungeons;
        (options.MaxCopies, options.MaxArenaCopies) = (1, 2);
        _world.MakeCopy("test_map").Should().NotBeNull();
        _world.MakeCopy("test_map").Should().BeNull("the dungeons' cap");

        _world.MakeCopy("test_map", arena: true).Should().NotBeNull("the arena's own cap, whatever the dungeons hold");
        _world.MakeCopy("test_map", arena: true).Should().NotBeNull("the second of the arena's two");
        _world.MakeCopy("test_map", arena: true).Should().BeNull("the arena's cap");
        (options.MaxCopies, options.MaxArenaCopies) = (30, 10);
    }

    [Fact]
    public async Task ACopyWithNobody_EndsByItself_AfterTheIdleTime_AndTheLimitHoldsAsync()
    {
        await _world.LoadAsync(TestContext.Current.CancellationToken);
        var options = _services.GetRequiredService<IOptions<GameOptions>>().Value.Dungeons;
        (options.MaxCopies, options.IdleSeconds) = (2, 10);
        _world.MakeCopy("test_map").Should().NotBeNull();
        var withPlayer = _world.MakeCopy("test_map")!;
        _world.MakeCopy("test_map").Should().BeNull("Game:Dungeons:MaxCopies");
        _world.MakeCopy("nowhere").Should().BeNull();
        var player = PlayerOn("Idle");
        withPlayer.SpawnEntity(player);
        _world.Update(Tick(0.2));

        _world.Update(Tick(9_000));
        _world.Copies.Should().HaveCount(2, "not yet");
        _world.Update(Tick(2_000));

        _world.Copies.Should().ContainSingle().Which.Should().BeSameAs(withPlayer, "the one with a player stays");
        _world.MakeCopy("test_map").Should().NotBeNull("there is room again");
        player.Dispose();
        (options.MaxCopies, options.IdleSeconds) = (30, 300);
    }

    [Fact]
    public async Task FiveHundredCopiesMadeAndClosed_LeaveTheFirstToTheCollectorAsync()
    {
        await _world.LoadAsync(TestContext.Current.CancellationToken);
        var first = MakeAndClose();
        for (var i = 0; i < 499; i++) MakeAndClose();

        for (var i = 0; i < 3; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        first.IsAlive.Should().BeFalse();

        WeakReference MakeAndClose()
        {
            var copy = _world.MakeCopy("test_map")!;
            copy.SpawnEntity(MonsterOn(copy));
            _world.Update(Tick(0.2));
            copy.Closing = true;
            _world.Update(Tick(0.2));
            _world.Copies.Should().BeEmpty();
            return new WeakReference(copy);
        }
    }

    private TickContext Tick(double elapsedMilliseconds)
    {
        var delta = TimeSpan.FromMilliseconds(elapsedMilliseconds);
        _timeProvider.Advance(delta);
        var now = _clock.Now;
        return new TickContext(_clock, delta, now);
    }
}