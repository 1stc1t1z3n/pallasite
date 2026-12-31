using AwesomeAssertions;
using Core.Tests.Extensions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Pallasite;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Core.Timekeeping;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Combat;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Monsters;
using Pallasite.API.Game.Types.Players;
using Pallasite.API.Game.World;
using Pallasite.Core.Event;
using Pallasite.Game;
using Pallasite.Game.Extensions;
using Pallasite.Game.Services;
using Pallasite.Game.World;
using Pallasite.Game.World.Entities;
using Pallasite.Game.Teleporters;
using Pallasite.Networking;
using Xunit;

namespace Core.Tests;

public class MapTests
{
    private SpawnPoint[] _spawnPoints = [];
    private Func<Coordinates, EMapAttributes> _ground = _ => EMapAttributes.NONE; // what the map says of each cell
    private int _failingMonster; // the n-th monster to spawn from now on throws, once
    private readonly FakeTimeProvider _timeProvider = new();
    private readonly ServerClock _clock;
    private readonly Map _map;
    private readonly Map _otherMap;
    private readonly Func<IServiceProvider, Map> _mapWith;
    private readonly IServiceProvider _provider;
    private readonly Func<TownCoordinates, Map> _mapWithTown;
    private readonly IWorld _world;
    private readonly GameServer _gameServer;
    private readonly EventSystem _events;
    private readonly ILogger _logger = Substitute.For<ILogger>();

    public MapTests()
    {
        var npcShopProvider = Substitute.For<INpcShopProvider>();
        npcShopProvider.Shops.Returns([]);
        var provider = new ServiceCollection()
            .AddKeyedSingleton<IPacketManager>(HostingOptions.MODE_GAME, (_, _) => Substitute.For<IPacketManager>())
            .AddSingleton(Substitute.For<ICommandManager>())
            .AddSingleton<IMonsterManager>(_ =>
            {
                var mock = Substitute.For<IMonsterManager>();
                mock.GetMonster(Arg.Any<uint>()).Returns(call => _failingMonster > 0 && --_failingMonster == 0
                    ? throw new InvalidOperationException("no proto")
                    : new MonsterData { Id = call.Arg<uint>(), TranslatedName = "TestMonster", Type = call.Arg<uint>() == Metin ? EEntityType.STONE : EEntityType.MONSTER, Rank = (byte)(call.Arg<uint>() == Boss ? EMonsterLevel.BOSS : EMonsterLevel.PAWN) });
                return mock;
            })
            .AddSingleton(Substitute.For<IAnimationManager>())
            .AddSingleton<ICacheManager>(_ =>
            {
                var mock = Substitute.For<ICacheManager>();
                mock.Subscribe().Returns(Substitute.For<IRedisSubscriber>());
                mock.KeysAsync(Arg.Any<string>()).Returns(_ => []);
                return mock;
            })
            .AddSingleton(npcShopProvider)
            .AddSingleton(Substitute.For<IServerBase>())
            .AddSingleton(Substitute.For<IItemManager>())
            .AddSingleton(Substitute.For<IDropProvider>())
            .AddSingleton(Substitute.For<IMapAttributeProvider>())
            .AddSingleton<IAtlasProvider>(_ =>
            {
                var mock = Substitute.For<IAtlasProvider>();
                mock.GetAsync(Arg.Any<IWorld>()).Returns(_ => [_map!]);
                return mock;
            })
            .AddSingleton<TimeProvider>(_ => _timeProvider)
            .AddSingleton<ServerClock>(_ => new ServerClock(_timeProvider))
            .AddSingleton<IConfiguration>(_ => new ConfigurationBuilder().Build())
            .AddSingleton<ISpawnGroupProvider>(_ =>
            {
                var mock = Substitute.For<ISpawnGroupProvider>();
                mock.GetSpawnGroupsAsync().Returns(_ =>
                [
                    new SpawnGroup
                    {
                        Id = 101,
                        Name = "TestGroup1",
                        Leader = 101,
                        Members = [new SpawnMember { Id = 101 }, new SpawnMember { Id = 101 }]
                    }
                ]);
                mock.GetSpawnGroupCollectionsAsync().Returns(_ =>
                [
                    // equal items but only one will be spawned
                    new SpawnGroupCollection
                    {
                        Id = 101,
                        Name = "TestGroupCollection",
                        Groups = [new SpawnGroupCollectionMember { Id = 101, Probability = 0.99f }]
                    },
                    new SpawnGroupCollection
                    {
                        Id = 101,
                        Name = "TestGroupCollection",
                        Groups = [new SpawnGroupCollectionMember { Id = 101, Probability = 0.99f }]
                    }
                ]);
                return mock;
            })
            .AddSingleton<IWorld, World>()
            .AddSingleton<Pallasite.API.Game.Party.IPartyManager, PartyManager>()
            .AddSingleton<ISpawnPointProvider>(_ =>
            {
                var mock = Substitute.For<ISpawnPointProvider>();
                mock.GetSpawnPointsForMapAsync(Arg.Any<string>()).Returns(_ => Task.FromResult(_spawnPoints));
                return mock;
            })
            .AddOptions<HostingOptions>(HostingOptions.MODE_GAME)
            .Configure(options =>
            {
                options.Port = 0;
                options.IpAddress = "127.0.0.1";
            })
            .Services
            .AddOptions<HostingOptions>().Services
            // these tests are of the respawn after a whole group is dead, and of the dynamic one: not the classic clock, which is the default
            .Configure<GameOptions>(options => options.Respawn.Classic = false)
            .AddPallasiteTestLogger()
            .AddSingleton<EventSystem>()
            .BuildServiceProvider();
        _clock = provider.GetRequiredService<ServerClock>();
        _gameServer = ActivatorUtilities.CreateInstance<GameServer>(provider);
        _events = provider.GetRequiredService<EventSystem>();
        var monsterManager = provider.GetRequiredService<IMonsterManager>();
        var animationManager = provider.GetRequiredService<IAnimationManager>();
        var cacheManager = provider.GetRequiredService<ICacheManager>();
        var spawnPointProvider = provider.GetRequiredService<ISpawnPointProvider>();
        var attributeProvider = provider.GetRequiredService<IMapAttributeProvider>();
        attributeProvider.GetAttributesAsync(Arg.Any<string>(), Arg.Any<Coordinates>(), Arg.Any<uint>(), Arg.Any<uint>(), Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromResult<IMapAttributeSet?>(new Ground(c => _ground(c))));
        var dropProvider = provider.GetRequiredService<IDropProvider>();
        var server = provider.GetRequiredService<IServerBase>();
        server.Clock.Returns(_clock);
        _world = provider.GetRequiredService<IWorld>();
        _map = NewMap("Test");
        _otherMap = NewMap("Other");
        _provider = provider;
        _mapWith = services => new Map(monsterManager, animationManager, cacheManager, _world, _logger,
            spawnPointProvider, attributeProvider, dropProvider, server,
            "Dyn", new Coordinates(), 4096, 4096, null, services);
        _mapWithTown = town => new Map(monsterManager, animationManager, cacheManager, _world, _logger,
            spawnPointProvider, attributeProvider, dropProvider, server,
            "Town", new Coordinates(), 4096, 4096, town, provider);

        Map NewMap(string name) => new(monsterManager, animationManager, cacheManager, _world, _logger,
            spawnPointProvider, attributeProvider, dropProvider, server,
            name, new Coordinates(), 4096, 4096, null, provider);
    }

    [Fact]
    public async Task Spawn_SingleEntityAsync()
    {
        _spawnPoints =
        [
            new SpawnPoint
            {
                Type = ESpawnPointType.MONSTER,
                Monster = 101,
                X = 500,
                Y = 500,
                RespawnTime = 0,
            }
        ];
        await _world.LoadAsync(TestContext.Current.CancellationToken);
        await _world.InitAsync();
        var ctx = Tick();
        _events.Update(ctx);
        _world.Update(ctx); // spawn entities

        _map.Entities.Should().HaveCount(1);
        var entity = _map.Entities.ElementAt(0);
        var mob = entity.Should().BeOfType<MonsterEntity>().Subject;
        mob.Proto.Id.Should().Be(101);
    }

    [Fact]
    public async Task Spawn_GroupAsync()
    {
        _spawnPoints =
        [
            new SpawnPoint
            {
                Type = ESpawnPointType.GROUP,
                Monster = 101,
                X = 500,
                Y = 500,
                RespawnTime = 0,
            }
        ];
        await _world.LoadAsync(TestContext.Current.CancellationToken);
        await _world.InitAsync();
        var ctx = Tick();
        _events.Update(ctx);
        _world.Update(ctx); // spawn entities

        _map.Entities.Should().HaveCount(3);
        var mobs = _map.Entities.Should().AllBeOfType<MonsterEntity>().Subject;
        mobs.Should().AllSatisfy(x => x.Proto.Id.Should().Be(101));
    }

    [Fact]
    public async Task Spawn_GroupCollectionAsync()
    {
        _spawnPoints =
        [
            new SpawnPoint
            {
                Type = ESpawnPointType.GROUP_COLLECTION,
                Monster = 101,
                X = 500,
                Y = 500,
                RespawnTime = 0,
            }
        ];
        await _world.LoadAsync(TestContext.Current.CancellationToken);
        await _world.InitAsync();
        var ctx = Tick();
        _events.Update(ctx);
        _world.Update(ctx); // spawn entities

        _map.Entities.Should().HaveCount(3);
        var mobs = _map.Entities.Should().AllBeOfType<MonsterEntity>().Subject;
        mobs.Should().AllSatisfy(x => x.Proto.Id.Should().Be(101));
    }

    [Fact]
    public void Update_EntityThatThrowsEveryTick_DoesNotStopTheOthers()
    {
        // "Tick failed": an exception in one entity aborted the rest of the map, and the maps after it, every tick
        var broken = Entity(1);
        broken.When(x => x.Update(Arg.Any<TickContext>())).Do(_ => throw new InvalidOperationException("broken"));
        var healthy = Entity(2);
        _map.SpawnEntity(broken); // first, so it runs before the healthy one
        _map.SpawnEntity(healthy);

        for (var i = 0; i < 3; i++) _map.Update(Tick(10));

        healthy.Received(3).Update(Arg.Any<TickContext>());
        // logged, but at most once a second (the three ticks take far less)
        _logger.ReceivedCalls().Count(x => x.GetMethodInfo().Name == nameof(ILogger.Log) &&
                                          x.GetArguments()[0] is LogLevel.Error).Should().Be(1);
    }

    [Fact]
    public void Update_OnDespawnThatThrows_StillDisposesTheEntity()
    {
        var leaving = Substitute.For<IEntity, IDisposable>();
        leaving.Vid.Returns(1u);
        leaving.When(x => x.OnDespawn()).Do(_ => throw new InvalidOperationException("despawn"));
        _map.SpawnEntity(leaving);
        _map.Update(Tick(10));

        _map.DespawnEntity(leaving);
        _map.Update(Tick(10));

        ((IDisposable)leaving).Received(1).Dispose();
        _map.Entities.Should().BeEmpty();
    }

    [Fact]
    public void Update_DespawnThatThrows_StillTakesTheEntityOffTheMap()
    {
        // CI: PlayerEntity.Dispose threw in the tick and left the player in the quad tree and nearby lists
        var neighbour = Entity(1);
        var leaving = Substitute.For<IEntity, IDisposable>();
        leaving.Vid.Returns(2u);
        ((IDisposable)leaving).When(x => x.Dispose()).Do(_ => throw new InvalidOperationException("dispose"));
        leaving.NearbyEntities.Returns(new NearbyEntityList([neighbour]));
        _map.SpawnEntity(neighbour);
        _map.SpawnEntity(leaving);
        _map.Update(Tick(10));

        _map.DespawnEntity(leaving);
        _map.Update(Tick(10));

        _map.Entities.Should().ContainSingle().Which.Should().BeSameAs(neighbour);
        neighbour.Received().RemoveNearbyEntity(leaving);
        leaving.Map.Should().BeNull();
    }

    [Fact]
    public void AnEntityThatCannotBeShown_IsLeftOutOfTheViewOfWhoEnters_AndNothingElseIsLost()
    {
        var broken = new Probe(1) { ShowFails = true };
        var healthy = new Probe(2);
        _map.SpawnEntity(broken);
        _map.SpawnEntity(healthy);
        _map.Update(Tick(10));
        var first = new Probe(3, EEntityType.PLAYER);
        var second = new Probe(4, EEntityType.PLAYER);
        _map.SpawnEntity(first);
        _map.SpawnEntity(second);

        _map.Update(Tick(10));

        _map.Entities.Should().Equal(broken, healthy, first, second);
        first.Map.Should().BeSameAs(_map);
        first.NearbyEntities.Should().BeEquivalentTo([healthy, second]);
        second.NearbyEntities.Should().BeEquivalentTo([healthy, first]);
        healthy.NearbyEntities.Should().BeEquivalentTo([first, second]);
        broken.NearbyEntities.Should().BeEmpty("the two are out of each other's view, not one of them only");
        ErrorLogs().Should().Be(1, "the second failure came within the same second");

        broken.ShowFails = false;
        first.PositionX++;
        _map.Update(Tick(10));
        first.NearbyEntities.Should().Contain(broken, "it is tried again when the player moves");
        broken.NearbyEntities.Should().Equal(first);
    }

    [Fact]
    public void AnEntryThatFails_LeavesThePlayerOffTheMap_AndDisconnected()
    {
        var player = Substitute.For<IPlayerEntity>();
        // read after the player is in the quad tree: the entry stops halfway
        player.Type.Returns(_ => throw new InvalidOperationException("entry"));
        var next = new Probe(2, EEntityType.PLAYER);
        _map.SpawnEntity(player);
        _map.SpawnEntity(next);

        _map.Update(Tick(10));

        _map.Entities.Should().Equal(next);
        next.NearbyEntities.Should().BeEmpty("the one that failed is not in the quad tree either");
        player.LastQuadTree.Should().BeNull();
        player.DidNotReceive().Map = Arg.Any<IMap?>();
        player.Received(1).Disconnect();
        ErrorLogs().Should().Be(1);
    }

    [Fact]
    public void ADisconnectThatFailsAfterAnEntryThatFails_DoesNotStopTheTick()
    {
        var player = Substitute.For<IPlayerEntity>();
        player.Type.Returns(_ => throw new InvalidOperationException("entry"));
        player.When(x => x.Disconnect()).Do(_ => throw new InvalidOperationException("disconnect"));
        var next = new Probe(2, EEntityType.PLAYER);
        _map.SpawnEntity(player);
        _map.SpawnEntity(next);

        _map.Update(Tick(10));

        _map.Entities.Should().Equal(next);
        next.Updates.Should().Be(1);
        player.LastQuadTree.Should().BeNull();
        ErrorLogs().Should().Be(2, "the entry and the disconnect, each with its own error");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ARespawnTimeOfZero_IsOneSecondOnlyAfterAnEntryThatFailedAsync(bool entryFails)
    {
        _spawnPoints =
        [
            new SpawnPoint { Type = ESpawnPointType.MONSTER, Monster = 101, X = 500, Y = 500, RespawnTime = 0 }
        ];
        await _world.LoadAsync(TestContext.Current.CancellationToken);
        await _world.InitAsync();
        // in the quad tree next to the monsters: who enters reads its type
        var neighbour = new Probe(uint.MaxValue) { PositionX = 50_000, PositionY = 50_000 };
        _map.SpawnEntity(neighbour);
        TickAll();
        Monsters().Should().ContainSingle();
        var vid = _world.GenerateVid(); // every monster made takes the next one

        neighbour.TypeFails = entryFails;
        _map.DespawnEntity(Monsters().Single());
        TickAll(); // it leaves
        for (var i = 0; i < 250; i++) TickAll();

        // the first comes back at once, as always; the ones after an entry that failed, once a second
        (_world.GenerateVid() - vid - 1).Should().Be(entryFails ? 3u : 1u);
        Monsters().Should().HaveCount(entryFails ? 0 : 1);

        neighbour.TypeFails = false;
        for (var i = 0; i < 101; i++) TickAll();
        var monster = Monsters().Should().ContainSingle().Subject;
        vid = _world.GenerateVid();
        _map.DespawnEntity(monster);
        TickAll();
        TickAll();
        (_world.GenerateVid() - vid - 1).Should().Be(1, "the pace is the one of the spawn point again");

        MonsterEntity[] Monsters() => [.. _map.Entities.OfType<MonsterEntity>()];

        void TickAll()
        {
            var ctx = Tick(10);
            _events.Update(ctx);
            _world.Update(ctx);
        }
    }

    [Fact]
    public void AMonsterWhoseEntryFails_LeavesAsAnyOther()
    {
        var broken = new Probe(1) { TypeFails = true };
        var next = new Probe(2, EEntityType.PLAYER);
        _map.SpawnEntity(broken);
        _map.SpawnEntity(next);

        _map.Update(Tick(10));

        _map.Entities.Should().Equal(next);
        broken.MapAtDespawn.Should().BeSameAs(_map, "its group is told to spawn again through the map");
        broken.Map.Should().BeNull();
        broken.LastQuadTree.Should().BeNull();
        broken.NearbyEntities.Should().BeEmpty();
        next.NearbyEntities.Should().BeEmpty();
    }

    [Fact]
    public void AMoveThatFails_LeavesNothingForTheNextMover()
    {
        // the same shared lists, when the move itself stops after it filled them
        const int far = 100_000;
        var healthy = new Probe(1);
        var mover = Substitute.For<IEntity>();
        mover.Type.Returns(EEntityType.PLAYER);
        mover.NearbyEntities.Returns(_ => throw new InvalidOperationException("move"));
        var elsewhere = new Probe(3, EEntityType.PLAYER) { PositionX = far };
        foreach (var entity in (IEntity[])[healthy, mover, elsewhere]) _map.SpawnEntity(entity);
        _map.Update(Tick(10));
        mover.PositionChanged.Returns(true);
        elsewhere.PositionX++;

        _map.Update(Tick(10));

        elsewhere.NearbyEntities.Should().BeEmpty();
        elsewhere.Updates.Should().Be(2);
        _map.Entities.Should().Contain(mover);
    }

    [Fact]
    public void AnEntityThatCannotBeHidden_StillLeavesEveryView_AndTheNextOneLeavesToo()
    {
        Probe[] viewers = [new(1, EEntityType.PLAYER), new(2, EEntityType.PLAYER)];
        var broken = new Probe(3) { HideFails = true };
        var next = new Probe(4);
        foreach (var entity in (Probe[])[.. viewers, broken, next]) _map.SpawnEntity(entity);
        _map.Update(Tick(10));
        viewers[1].NearbyEntities.Should().BeEquivalentTo([viewers[0], broken, next]);

        _map.DespawnEntity(broken);
        _map.DespawnEntity(next);
        _map.Update(Tick(10));

        _map.Entities.Should().Equal(viewers);
        viewers[0].NearbyEntities.Should().Equal(viewers[1]);
        viewers[1].NearbyEntities.Should().Equal(viewers[0]);
        broken.Map.Should().BeNull();
        broken.LastQuadTree.Should().BeNull();
        ErrorLogs().Should().Be(1);
    }

    [Fact]
    public void AMoveNextToAnEntityThatCannotBeShown_DoesNotReachTheViewOfTheNextMover()
    {
        // the lists of the move are shared by every entity: the ones left behind by a failure went to the next mover
        const int far = 100_000;
        var broken = new Probe(1) { ShowFails = true };
        var healthy = new Probe(2);
        var mover = new Probe(3, EEntityType.PLAYER) { PositionX = far };
        var elsewhere = new Probe(4, EEntityType.PLAYER) { PositionX = 2 * far };
        foreach (var entity in (Probe[])[broken, healthy, mover, elsewhere]) _map.SpawnEntity(entity);
        _map.Update(Tick(10));
        mover.PositionX = 0;
        elsewhere.PositionX++;

        _map.Update(Tick(10));
        elsewhere.PositionX++;
        _map.Update(Tick(10));

        mover.NearbyEntities.Should().Equal(healthy);
        healthy.NearbyEntities.Should().Equal(mover);
        broken.NearbyEntities.Should().BeEmpty();
        elsewhere.NearbyEntities.Should().BeEmpty();
        elsewhere.Updates.Should().Be(3, "it lost no tick");

        mover.PositionX = far;
        healthy.HideFails = true;
        _map.Update(Tick(10));
        mover.NearbyEntities.Should().BeEmpty();
        healthy.NearbyEntities.Should().BeEmpty();
        elsewhere.Updates.Should().Be(4);
    }

    [Theory]
    [InlineData(1, 3)] // the leader: nothing of the group is there
    [InlineData(2, 1)] // the leader is there and brings the group back when it dies: never a second one
    public async Task ARespawnThatFails_IsTriedAgain_WithoutDoubleMonstersAsync(int failingMonster, int expected)
    {
        _spawnPoints =
        [
            new SpawnPoint { Type = ESpawnPointType.GROUP, Monster = 101, X = 500, Y = 500, RespawnTime = 5 }
        ];
        await _world.LoadAsync(TestContext.Current.CancellationToken);
        await _world.InitAsync();
        _world.Update(Tick());
        foreach (var monster in _map.Entities.ToArray()) _map.DespawnEntity(monster);
        _world.Update(Tick());
        _map.Entities.Should().BeEmpty();

        _failingMonster = failingMonster;
        for (var i = 0; i < 4; i++)
        {
            var ctx = Tick(5000);
            _events.Update(ctx);
            _world.Update(ctx);
        }

        _map.Entities.Should().HaveCount(expected);
        _events.Count.Should().Be(0);
    }

    [Fact]
    public void GetEntity_FindsTheOnesOnTheMap_AndNoOther()
    {
        Probe[] entities = [new(1), new(2, EEntityType.PLAYER), new(3)];
        foreach (var entity in entities) _map.SpawnEntity(entity);
        _map.GetEntity(1).Should().BeNull("it enters in the next tick");

        _map.Update(Tick(10));

        foreach (var entity in entities) _map.GetEntity(entity.Vid).Should().BeSameAs(entity);
        _map.GetEntity(0).Should().BeNull();
        _map.GetEntity(99).Should().BeNull();

        _map.DespawnEntity(entities[1]);
        _map.GetEntity(2).Should().BeSameAs(entities[1], "it leaves in the next tick");
        _map.Update(Tick(10));

        _map.GetEntity(2).Should().BeNull();
        _map.GetEntity(1).Should().BeSameAs(entities[0]);
        _map.GetEntity(3).Should().BeSameAs(entities[2]);
        _map.Entities.Should().Equal([entities[0], entities[2]], "the updates keep the order of entry");
    }

    [Fact]
    public void GetEntity_DoesNotFindOneThatDidNotEnter()
    {
        var broken = new Probe(1) { TypeFails = true };
        var outside = new Probe(2) { PositionX = -1 };
        var next = new Probe(3, EEntityType.PLAYER);
        foreach (var entity in (Probe[])[broken, outside, next]) _map.SpawnEntity(entity);

        _map.Update(Tick(10));

        _map.GetEntity(1).Should().BeNull();
        _map.GetEntity(2).Should().BeNull();
        _map.GetEntity(3).Should().BeSameAs(next);
    }

    [Fact]
    public void GetEntity_AfterAChangeOfMap_FindsItOnlyOnTheNewOne()
    {
        var entity = new Probe(1, EEntityType.PLAYER);
        _map.SpawnEntity(entity);
        _map.Update(Tick(10));

        _map.DespawnEntity(entity);
        _map.Update(Tick(10));
        _otherMap.SpawnEntity(entity);
        _otherMap.Update(Tick(10));

        _map.GetEntity(1).Should().BeNull();
        _otherMap.GetEntity(1).Should().BeSameAs(entity);
    }

    [Fact]
    public void GetEntity_WithARepeatedVid_KeepsTheFirst_WhenTheOtherLeaves()
    {
        // World.GenerateVid never repeats one, but an entity that leaves must not take another's place with it
        var first = new Probe(1);
        var second = new Probe(1);
        _map.SpawnEntity(first);
        _map.SpawnEntity(second);
        _map.Update(Tick(10));
        _map.GetEntity(1).Should().BeSameAs(first);

        _map.DespawnEntity(second);
        _map.Update(Tick(10));

        _map.GetEntity(1).Should().BeSameAs(first);
        _map.Entities.Should().Equal(first);
    }

    private int EmptyPointLogs() => _logger.ReceivedCalls().Count(x =>
        x.GetMethodInfo().Name == nameof(ILogger.Log) && x.GetArguments()[0] is LogLevel.Warning &&
        x.GetArguments()[2]?.ToString()?.Contains("found no free ground and is not full", StringComparison.Ordinal) == true);

    private async Task RunAsync(double milliseconds)
    {
        var ctx = Tick(milliseconds);
        _events.Update(ctx);
        _world.Update(ctx);
        await Task.CompletedTask;
    }

    // The respawn times that follow the share of the map that stands (docs/design/monsters/dynamic-respawn.md)

    /// <summary>The services of the tests with the options of the game that a test chooses</summary>
    private sealed class WithOptions(IServiceProvider inner, GameOptions options) : IServiceProvider
    {
        public object? GetService(Type serviceType) => serviceType == typeof(IOptions<GameOptions>) ? Options.Create(options) : inner.GetService(serviceType);
    }

    private static SpawnPoint[] Points(int normal, params uint[] others) =>
    [
        .. Enumerable.Range(0, normal).Select(i => new SpawnPoint { Type = ESpawnPointType.MONSTER, Monster = 101, X = 500 + i * 20, Y = 500, RespawnTime = 100 }),
        .. others.Select((id, i) => new SpawnPoint { Type = ESpawnPointType.MONSTER, Monster = id, X = 500 + i * 20, Y = 900, RespawnTime = 100 }),
    ];

    private async Task<(Map Map, SpawnPoint[] Points)> StartDynamicAsync(RespawnOptions options, int normal = 10, params uint[] others)
    {
        var points = Points(normal, others);
        return await StartDynamicAsync(options, points);
    }

    private async Task<(Map Map, SpawnPoint[] Points)> StartDynamicAsync(RespawnOptions options, SpawnPoint[] points)
    {
        _spawnPoints = points;
        await _world.LoadAsync(TestContext.Current.CancellationToken); // the groups
        var map = _mapWith(new WithOptions(_provider, new GameOptions { Respawn = options }));
        await map.InitializeAsync();
        map.Update(Tick(10));
        return (map, points);
    }

    private static RespawnOptions On(double min = 1.0 / 3.0) => new() { Classic = false, Dynamic = true, MinFactor = min };

    /// <summary>Kills the first ones of a kind: the ones that count (the normal monsters) or, with <paramref name="id"/>, those of that id</summary>
    private void Kill(Map map, int count, uint id = 101)
    {
        foreach (var monster in map.Entities.OfType<MonsterEntity>().Where(m => m.EntityClass == id).Take(count).ToArray()) map.DespawnEntity(monster);
        map.Update(Tick(10));
    }

    private static TimeSpan Time(Map map, SpawnPoint point) => map.RespawnAfter(point.CurrentGroup!, point);

    [Fact]
    public async Task AFullMap_BringsThemBackAtTheTimeOfThePoint()
    {
        var (map, points) = await StartDynamicAsync(On());

        Time(map, points[0]).Should().Be(TimeSpan.FromSeconds(100));
    }

    [Theory]
    [InlineData(9, 90)]
    [InlineData(5, 50)] // half of them stand: half of the time
    [InlineData(2, 33.333333333333336)] // nearly none: the lowest factor, a third
    [InlineData(1, 33.333333333333336)]
    public async Task WhenFewStand_TheyComeBackSooner_ButNotUnderTheLowestFactor(int standing, double seconds)
    {
        var (map, points) = await StartDynamicAsync(On());
        Kill(map, 10 - standing);

        Time(map, points[0]).Should().Be(TimeSpan.FromSeconds(seconds));
    }

    [Fact]
    public async Task AMetinAndABoss_AreNeitherSpedUpNorCounted()
    {
        var (map, points) = await StartDynamicAsync(On(), 4, Metin, Boss); // 4 normal, one metin, one boss
        Kill(map, 1, Metin);
        Kill(map, 1, Boss);
        Kill(map, 2); // 2 of 4 normal stand: a half. Were the metin and the boss counted, 2 of 6 would be a third

        Time(map, points[0]).Should().Be(TimeSpan.FromSeconds(50));
        Time(map, points[4]).Should().Be(TimeSpan.FromSeconds(100), "the metin keeps its time");
        Time(map, points[5]).Should().Be(TimeSpan.FromSeconds(100), "the boss keeps its time");
    }

    [Fact]
    public async Task ACopyHasItsOwnCounters()
    {
        var (map, points) = await StartDynamicAsync(On());
        Kill(map, 5);
        var copy = Map.CopyOf(map, 1);

        Time(copy, points[0]).Should().Be(TimeSpan.FromSeconds(100), "the copy stands for nothing of the map's");
        Time(map, points[0]).Should().Be(TimeSpan.FromSeconds(50));
    }

    [Theory]
    [InlineData(false, null, null, 100_000.0)] // off: the time of the file, to the millisecond
    [InlineData(true, false, null, 100_000.0)] // on, but this map says no
    [InlineData(false, true, null, 33_333.333333333336)] // off, but this map says yes (only 1 of 10 stands: the floor)
    [InlineData(true, null, 0.5, 50_000.0)] // another lowest factor for this map
    public async Task TheOptions_SwitchItOffOrOnOrChangeTheFloor_ByMap(bool dynamic, bool? mapEnabled, double? mapFactor, double expectedMilliseconds)
    {
        var options = new RespawnOptions { Classic = false, Dynamic = dynamic };
        if (mapEnabled is not null || mapFactor is not null) options.DynamicMaps["dyn"] = new DynamicMapOptions { Enabled = mapEnabled, MinFactor = mapFactor };
        var (map, points) = await StartDynamicAsync(options);
        Kill(map, 9);

        Time(map, points[0]).TotalMilliseconds.Should().BeApproximately(expectedMilliseconds, 0.001);
    }

    [Fact]
    public async Task ADeathFollowedByManyAtOnce_GetsEachItsOwnShare_InTheTick()
    {
        var (map, _) = await StartDynamicAsync(On());
        Kill(map, 8); // each of the 8 sets its time at the moment it dies: 90 s, 80, ... and from the seventh on, the floor (33.3 s)
        map.Entities.OfType<MonsterEntity>().Should().HaveCount(2);

        _events.Update(Tick(34_000));
        map.Update(Tick(10));
        map.Entities.OfType<MonsterEntity>().Should().HaveCount(4, "the last two that died come back first");

        _events.Update(Tick(70_000));
        map.Update(Tick(10));
        map.Entities.OfType<MonsterEntity>().Should().HaveCount(10);
    }

    /// <summary>
    /// A group comes back only when its last member is gone, so it counts whole until then: whoever kills all but one of many groups does not
    /// make the map look thin, and every point keeps the time of the file
    /// </summary>
    [Fact]
    public async Task AGroupCountsWholeUntilItsLastMemberDies()
    {
        var points = Enumerable.Range(0, 6).Select(i => new SpawnPoint { Type = ESpawnPointType.GROUP, Monster = 101, X = 500 + i * 20, Y = 500, RespawnTime = 100 }).ToArray();
        var (map, _) = await StartDynamicAsync(On(), points);
        foreach (var point in points) point.CurrentGroup!.Monsters.Should().HaveCount(3);

        foreach (var point in points)
        {
            foreach (var monster in point.CurrentGroup!.Monsters.Take(2).ToArray()) map.DespawnEntity(monster); // one survivor each
        }

        map.Update(Tick(10));
        foreach (var point in points) point.CurrentGroup!.Monsters.Should().HaveCount(1);
        Time(map, points[0]).Should().Be(TimeSpan.FromSeconds(100), "18 of 18 still count: the groups are whole until the last one dies");

        var last = points[0].CurrentGroup!;
        map.DespawnEntity(last.Monsters.Single());
        map.Update(Tick(10));
        Time(map, points[0]).TotalSeconds.Should().BeApproximately(100.0 * 15 / 18, 1e-6, "its three left together: 15 of 18 stand");
    }

    [Theory]
    [InlineData(0.0, false)]
    [InlineData(-1.0, false)]
    [InlineData(1.5, false)]
    [InlineData(1.0, true)]
    [InlineData(0.1, true)]
    [InlineData(0.09, false)]
    [InlineData(0.01, false)]
    public void TheLowestFactor_IsAboveZeroAndAtMostOne(double factor, bool valid)
    {
        new RespawnOptions { MinFactor = factor }.IsValid.Should().Be(valid);
        new RespawnOptions { DynamicMaps = { ["a"] = new DynamicMapOptions { MinFactor = factor } } }.IsValid.Should().Be(valid);
    }

    private static TownCoordinates Town(uint common, uint shinsoo, uint chunjo, uint jinno) => new()
    {
        Common = new Coordinates(common, 10), Shinsoo = new Coordinates(shinsoo, 10), Chunjo = new Coordinates(chunjo, 10),
        Jinno = new Coordinates(jinno, 10)
    };

    [Fact]
    public async Task ATownPointOnBlockedGround_TakesTheNearestOneThatServes_AndIsNamedWithItsMapAsync()
    {
        _ground = c => c.X is >= 5000 and < 6000 ? EMapAttributes.BLOCK : EMapAttributes.NONE; // inside the rock
        var map = _mapWithTown(Town(10, 20, 55, 58)); // in file units, times 100 in the world: Chunjo and Jinno are in the rock, Shinsoo is nearer to them than common
        await map.InitializeAsync();

        map.TownCoordinates!.Chunjo.X.Should().Be(2000u);
        map.TownCoordinates.Jinno.X.Should().Be(2000u);
        map.TownCoordinates.Common.X.Should().Be(1000u);
        Warnings().Should().Be(2);
    }

    [Fact]
    public async Task ATownPointOutsideTheMap_IsReplacedAsync()
    {
        var map = _mapWithTown(Town(10, 10, 10, 9_000_000));
        await map.InitializeAsync();

        map.TownCoordinates!.Jinno.X.Should().Be(1000u);
    }

    [Fact]
    public async Task WithNoTownPointOnWalkableGround_TheMapHasNoneAsync()
    {
        _ground = _ => EMapAttributes.BLOCK;
        var map = _mapWithTown(Town(10, 20, 30, 40));
        await map.InitializeAsync();

        map.TownCoordinates.Should().BeNull();
    }

    private static SpawnPoint WideGroupPoint() =>
        new() { Type = ESpawnPointType.GROUP, Monster = 101, X = 500, Y = 500, RangeX = 200, RangeY = 200, RespawnTime = 5 };

    [Fact]
    public async Task AMemberThatFindsNoGroundAtThePoint_IsPlacedAroundTheLeaderAsync()
    {
        Coordinates? leader = null;
        _ground = c =>
        {
            leader ??= c; // the leader's first draw is free; after it only the ground next to the leader is
            return Math.Abs((long)c.X - leader.Value.X) <= 600 && Math.Abs((long)c.Y - leader.Value.Y) <= 600
                ? EMapAttributes.NONE
                : EMapAttributes.BLOCK;
        };

        await StartAsync(WideGroupPoint());

        _map.Entities.Should().HaveCount(3, "the two members were put next to the leader: none is skipped for ever");
    }

    [Fact]
    public async Task AMemberThatFindsNoGroundAnywhere_IsTriedAgainAfterTheTimeOfTheGroup_NeverAsASecondGroupAsync()
    {
        var calls = 0;
        _ground = _ => calls++ == 0 ? EMapAttributes.NONE : EMapAttributes.BLOCK; // the leader's first draw is free, then nothing is
        _spawnPoints = [WideGroupPoint()];
        await _world.LoadAsync(TestContext.Current.CancellationToken);
        await _map.InitializeAsync();
        _world.Update(Tick());
        _map.Entities.Should().HaveCount(1, "only the leader stands");
        var point = _spawnPoints[0];

        _ground = _ => EMapAttributes.NONE;
        await RunAsync(5000);
        await RunAsync(10);

        _map.Entities.Should().HaveCount(3, "the members came after the time of the group");
        point.CurrentGroup!.Monsters.Should().HaveCount(3);
        _events.Count.Should().Be(0, "nothing is left to try");
    }

    [Fact]
    public async Task ClosingTheMap_StopsTheTriesOfTheMissingMembersAsync()
    {
        var calls = 0;
        _ground = _ => calls++ == 0 ? EMapAttributes.NONE : EMapAttributes.BLOCK;
        _spawnPoints = [WideGroupPoint()];
        await _world.LoadAsync(TestContext.Current.CancellationToken);
        await _map.InitializeAsync();
        _world.Update(Tick());
        _events.Count.Should().BeGreaterThan(0);

        _map.StopSpawning();
        _ground = _ => EMapAttributes.NONE;
        await RunAsync(20_000);

        _events.Count.Should().Be(0);
        _map.Entities.Should().HaveCount(1, "nothing spawned after it stopped");
    }

    [Fact]
    public async Task EmptyingTheMapForClosing_LeavesNoTryOfTheMissingMembersBehindAsync()
    {
        var calls = 0;
        _ground = _ => calls++ == 0 ? EMapAttributes.NONE : EMapAttributes.BLOCK;
        _spawnPoints = [WideGroupPoint()];
        await _world.LoadAsync(TestContext.Current.CancellationToken);
        await _map.InitializeAsync();
        _world.Update(Tick());
        _events.Count.Should().BeGreaterThan(0);

        _map.EmptyForClosing();

        _events.Count.Should().Be(0, "a closed copy keeps nothing alive in the event system");
        _ground = _ => EMapAttributes.NONE;
        await RunAsync(20_000);
        _map.Entities.Should().BeEmpty("the leader went with the close and nobody comes after");
        _events.Count.Should().Be(0, "the last member left a tick later, and its respawn is not made either");
    }

    [Fact]
    public async Task APointThatKeepsFindingNoGround_SaysSoOncePerHour_AndCountsOnceInTheMetricAsync()
    {
        _ground = _ => EMapAttributes.BLOCK;
        var counted = 0;
        using var listener = new System.Diagnostics.Metrics.MeterListener();
        listener.InstrumentPublished = (instrument, l) =>
        {
            if (instrument.Name == "SpawnPointsWithoutGround") l.EnableMeasurementEvents(instrument);
        };
        listener.SetMeasurementEventCallback<int>((_, value, _, _) => Interlocked.Add(ref counted, value));
        listener.Start();
        _spawnPoints = [new SpawnPoint { Type = ESpawnPointType.MONSTER, Monster = 101, X = 500, Y = 500, RespawnTime = 5 }];
        await _world.LoadAsync(TestContext.Current.CancellationToken);
        await _map.InitializeAsync();
        EmptyPointLogs().Should().Be(0, "the start has one line for the whole map");

        for (var i = 0; i < 100; i++) await RunAsync(5000); // many tries inside the hour
        EmptyPointLogs().Should().Be(0);
        Volatile.Read(ref counted).Should().Be(1, "the point counts once, however many tries");

        for (var i = 0; i < 720; i++) await RunAsync(5000); // an hour passed
        EmptyPointLogs().Should().Be(1, "the point speaks once an hour at most, with a line of its own");
        for (var i = 0; i < 100; i++) await RunAsync(5000);
        EmptyPointLogs().Should().Be(1);

        _ground = _ => EMapAttributes.NONE;
        await RunAsync(5000);
        await RunAsync(10);
        _map.Entities.Should().HaveCount(1);
        Volatile.Read(ref counted).Should().Be(0, "found ground: it no longer counts");
    }

    private int ErrorLogs() => _logger.ReceivedCalls().Count(x =>
        x.GetMethodInfo().Name == nameof(ILogger.Log) && x.GetArguments()[0] is LogLevel.Error);

    /// <summary>A real entity (its views, its place in the quad tree) that others may fail to show or hide</summary>
    private sealed class Probe(uint vid, EEntityType type = EEntityType.MONSTER)
        : Entity(Substitute.For<IAnimationManager>(), vid)
    {
        public bool ShowFails { get; set; }
        public bool HideFails { get; set; }
        public int Updates { get; private set; }

        /// <summary>Read after the entity is in the quad tree: its entry stops halfway</summary>
        public bool TypeFails { get; set; }
        public IMap? MapAtDespawn { get; private set; }

        public override EEntityType Type => TypeFails ? throw new InvalidOperationException("entry") : type;
        public override byte HealthPercentage => 100;
        public override void Update(TickContext ctx) => Updates++;

        protected override void OnNewNearbyEntity(IEntity entity)
        {
            if (type == EEntityType.PLAYER) entity.ShowEntity(null!);
        }

        protected override void OnRemoveNearbyEntity(IEntity entity)
        {
            if (type == EEntityType.PLAYER) entity.HideEntity(null!);
        }

        public override void ShowEntity(IConnection connection)
        {
            if (ShowFails) throw new InvalidOperationException("show");
        }

        public override void HideEntity(IConnection connection)
        {
            if (HideFails) throw new InvalidOperationException("hide");
        }

        public override void OnDespawn() => MapAtDespawn = Map;

        public override EBattleType GetBattleType() => EBattleType.MELEE;
        public override int GetMinDamage() => 0;
        public override int GetMaxDamage() => 0;
        public override int GetBonusDamage() => 0;
        public override uint GetPoint(EPoint point) => 0;

        public override void SetPoint(EPoint point, uint value)
        {
        }

        public override void AddPoint(EPoint point, int value)
        {
        }
    }

    private static IEntity Entity(uint vid)
    {
        var entity = Substitute.For<IEntity>();
        entity.Vid.Returns(vid);
        return entity;
    }

    private const uint Metin = 8001, Boss = 8002;

    private sealed class Ground(Func<Coordinates, EMapAttributes> at) : IMapAttributeSet
    {
        public EMapAttributes GetAttributesAt(Coordinates coords) => at(coords);
    }

    private async Task StartAsync(params SpawnPoint[] points)
    {
        _spawnPoints = points;
        await _world.LoadAsync(TestContext.Current.CancellationToken);
        await _world.InitAsync();
        _world.Update(Tick());
    }

    private void Wave(int seconds)
    {
        var ctx = Tick(seconds * 1000);
        _events.Update(ctx);
        _world.Update(ctx);
    }

    private int Warnings() => _logger.ReceivedCalls().Count(c => c.GetMethodInfo().Name == "Log" && c.GetArguments()[0] is LogLevel.Warning);

    /// <summary>S2-73: blocked ground is refused where the monster would stand; with no free ground nothing is born and the map says so once</summary>
    [Fact]
    public async Task Spawn_OnlyBlockedGround_NothingIsBorn_AndTheMapLogsOneLineAsync()
    {
        _ground = _ => EMapAttributes.BLOCK;
        await StartAsync(new SpawnPoint { Type = ESpawnPointType.MONSTER, Monster = 101, X = 500, Y = 500 },
            new SpawnPoint { Type = ESpawnPointType.MONSTER, Monster = 101, X = 600, Y = 600 });

        _map.Entities.Should().BeEmpty();
        Warnings().Should().Be(1, "one line per map at the start, not one per spawn point");
    }

    [Theory]
    [InlineData(EMapAttributes.BLOCK)]
    [InlineData(EMapAttributes.OBJECT)]
    [InlineData(EMapAttributes.NON_PVP)] // a safe zone
    public async Task Spawn_HalfTheGroundIsNotFree_TheMonsterStandsOnTheFreeHalfAsync(EMapAttributes flag)
    {
        _ground = c => c.X < 50000 ? flag : EMapAttributes.NONE;
        await StartAsync(new SpawnPoint { Type = ESpawnPointType.MONSTER, Monster = 101, X = 500, Y = 500 });

        _map.Entities.OfType<MonsterEntity>().Should().NotBeEmpty().And.OnlyContain(x => x.PositionX >= 50000);
    }

    [Fact]
    public async Task Spawn_AMetin_NeedsFreeGroundTooAsync()
    {
        _ground = _ => EMapAttributes.BLOCK;
        await StartAsync(new SpawnPoint { Type = ESpawnPointType.MONSTER, Monster = Metin, X = 500, Y = 500 });
        _map.Entities.Should().BeEmpty("a metin on blocked ground cannot be reached by a sword");
    }

    [Fact]
    public async Task Spawn_AMetinOnFreeGround_IsBornAsync()
    {
        await StartAsync(new SpawnPoint { Type = ESpawnPointType.MONSTER, Monster = Metin, X = 500, Y = 500 });

        _map.Entities.OfType<MonsterEntity>().Should().ContainSingle().Which.IsStone.Should().BeTrue();
    }

    [Fact]
    public async Task Spawn_ASingleMonsterThatFoundNoPlace_IsTriedAgainAfterItsRespawnTimeAsync()
    {
        _ground = _ => EMapAttributes.BLOCK;
        await StartAsync(new SpawnPoint { Type = ESpawnPointType.MONSTER, Monster = 101, X = 500, Y = 500, RespawnTime = 5 });
        _map.Entities.Should().BeEmpty();

        _ground = _ => EMapAttributes.NONE; // the retry only needs the ground
        Wave(4);
        _map.Entities.Should().BeEmpty("not before its respawn time");
        Wave(2);
        _map.Entities.Should().ContainSingle();
    }

    [Fact]
    public async Task Spawn_AGroupWhoseLeaderFoundNoPlace_IsTriedAgain_AndNotTwiceAsync()
    {
        _ground = _ => EMapAttributes.BLOCK;
        await StartAsync(new SpawnPoint { Type = ESpawnPointType.GROUP, Monster = 101, X = 500, Y = 500, RespawnTime = 5 });
        _map.Entities.Should().BeEmpty();

        _ground = _ => EMapAttributes.NONE;
        Wave(6);
        _map.Entities.Should().HaveCount(3, "the leader and its two members");
        Wave(20);
        _map.Entities.Should().HaveCount(3, "a group that stands is not spawned again");
    }

    [Fact]
    public async Task Spawn_FreeGround_ChangesNothing_AndNothingIsLoggedAsync()
    {
        await StartAsync(new SpawnPoint { Type = ESpawnPointType.GROUP, Monster = 101, X = 500, Y = 500 });

        _map.Entities.Should().HaveCount(3);
        Warnings().Should().Be(0);
    }

    private TickContext Tick(double elapsedMilliseconds = 0)
    {
        var delta = TimeSpan.FromMilliseconds(elapsedMilliseconds);
        _timeProvider.Advance(delta);
        var now = _clock.Now;
        return new TickContext(_clock, delta, now);
    }
}