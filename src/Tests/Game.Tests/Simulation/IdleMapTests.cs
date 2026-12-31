using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Combat;
using Pallasite.API.Game.Types.Entities;
using Pallasite.Core.Event;
using Pallasite.Core.Utils;
using Pallasite.Game;
using Pallasite.Game.Extensions;
using Pallasite.Game.Mining;
using Pallasite.Game.Services;
using Pallasite.Game.World;
using Pallasite.Game.World.AI;
using Pallasite.Game.World.Entities;
using Pallasite.Tests;

namespace Game.Tests;

/// <summary>
/// The tick visits only what is awake (docs/design/world/idle-maps.md): a map without players costs nothing, and whoever arrives finds it as it
/// would have been. What a map with players shows is compared tick by tick in <see cref="SleepingMonsterTests"/>
/// </summary>
public class IdleMapTests
{
    private const int LEASH = 1500; // AggroOptions.WanderRadius

    private static Map MapOf(TickWorld world) => (Map)world.World.GetMapAt(0, 0)!;

    private static void Run(TickWorld world, int ms, int step = 10)
    {
        for (var i = 0; i < ms; i += step) world.ServerTick(step);
    }

    /// <summary>A world whose only player has left the map</summary>
    private static (TickWorld World, Map Map, PlayerEntity Player) Empty(int mobs = 100, int respawnTime = 0, IReadOnlyDictionary<string, string?>? settings = null)
    {
        var world = new TickWorld(mobs, players: 1, spreadMobs: true, dice: new Random(5), respawnTime: respawnTime, settings: settings);
        var player = world.Players[0];
        player.Health = int.MaxValue;
        world.World.DespawnEntity(player);
        Run(world, 5000);
        var map = MapOf(world);
        map.PlayerCount.Should().Be(0);
        return (world, map, player);
    }

    private static void Arrive(TickWorld world, PlayerEntity player, int x, int y)
    {
        (player.PositionX, player.PositionY) = (x, y);
        world.World.SpawnEntity(player);
        world.ServerTick(10);
        player.Map.Should().NotBeNull();
    }

    [Fact]
    public void WithoutPlayers_TheTickVisitsNoMonster()
    {
        var (world, map, _) = Empty();
        using var _w = world;
        var places = world.Monsters.Select(m => (m.PositionX, m.PositionY)).ToList();
        var before = map.Visits;

        Run(world, 60_000);

        (map.Visits - before).Should().Be(0);
        world.Monsters.Select(m => (m.PositionX, m.PositionY)).Should().Equal(places, "nobody is there to see a step");
        world.LoggedErrors.Should().Be(0);
    }

    /// <summary>
    /// Whoever has the map as his but is not in it (never entered, or gone) is not updated: a session that ended would save its old gold over the new one
    /// </summary>
    [Fact]
    public void WhoIsNotInTheMap_IsNotVisited_AndOnceInItOncePerTick()
    {
        var (world, map, player) = Empty(0);
        using var _w = world;
        var before = map.Visits;

        player.Map = map;
        player.Move(player.PositionX + 100, player.PositionY);
        Run(world, 1000);
        map.Visits.Should().Be(before);

        Arrive(world, player, 200_000, 200_000);
        before = map.Visits;
        Run(world, 1000);
        map.Visits.Should().Be(before + 100);
    }

    [Fact]
    public void WithAPlayerFarAway_TheTickVisitsOnlyHimAndThoseWalking()
    {
        const int MOBS = 100, TICKS = 6000;
        using var world = new TickWorld(MOBS, players: 1, spreadMobs: true, dice: new Random(5));
        world.Players[0].Move(200_000, 200_000);
        Run(world, 1000);
        var before = MapOf(world).Visits;

        Run(world, TICKS * 10);

        // a step takes at most 1.4 s of each 10 to 20
        (MapOf(world).Visits - before).Should().BeInRange(TICKS + 1, TICKS + TICKS * MOBS * 15 / 100);
    }

    [Fact]
    public void APlayerArrivesAfterALongTime_TheyStandByTheirPlacesAndWanderAgainOneByOne()
    {
        var (world, _, player) = Empty();
        using var _w = world;
        var mobs = world.Monsters;
        var stood = mobs.Select(m => (X: m.PositionX, Y: m.PositionY)).ToList();
        Run(world, 600_000, 100);

        Arrive(world, player, 200_000, 200_000);

        var arrived = world.Now;
        mobs.Count(m => m.State == EEntityState.MOVING).Should().BeLessThan(5, "the steps of ten minutes do not come at once");
        var most = 0;
        for (var i = 0; i < 2000; i++)
        {
            world.ServerTick(10);
            most = Math.Max(most, mobs.Count(m => m.MovementStart == world.Now));
        }

        most.Should().BeLessThan(6, "each at a moment of its own");
        mobs.Should().OnlyContain(m => m.MovementStart > arrived, "a step comes 0 to 20 s after he does");
        for (var i = 0; i < mobs.Count; i++)
            MathUtils.Distance(mobs[i].PositionX, mobs[i].PositionY, stood[i].X, stood[i].Y).Should().BeLessThan(2 * LEASH);
    }

    [Fact]
    public void AnAggressiveMonsterThatSleptOn_SeesThePlayerWhoArrives()
    {
        var (world, _, player) = Empty(1);
        using var _w = world;
        var mob = world.Monsters[0];
        ((SimpleBehaviour)mob.Behaviour!).IsAggressive = true;
        Run(world, 120_000, 100);

        Arrive(world, player, mob.PositionX + 1500, mob.PositionY);
        mob.Target.Should().Be(player);
        var from = mob.PositionX;
        Run(world, 500);

        mob.PositionX.Should().BeGreaterThan(from, "it runs to him");
    }

    [Fact]
    public void ThePlayerLeavesInAFight_TheMonsterLetsGoAndRests()
    {
        var (world, map, player) = Empty(1);
        using var _w = world;
        var mob = world.Monsters[0];
        Arrive(world, player, mob.PositionX + 3000, mob.PositionY);
        mob.Damage(player, EDamageType.NORMAL, 10);
        Run(world, 1000);
        mob.State.Should().Be(EEntityState.MOVING);

        world.World.DespawnEntity(player);
        Run(world, 60_000);

        mob.Target.Should().BeNull();
        var before = map.Visits;
        Run(world, 60_000);
        map.Visits.Should().Be(before);
    }

    [Fact]
    public void AMonsterLeftAwayFromItsPlace_WalksBackWithNobodyThere_ThenRests()
    {
        var (world, map, _) = Empty(1);
        using var _w = world;
        var mob = world.Monsters[0];
        var (x, y) = (mob.PositionX, mob.PositionY);
        mob.Move(x + 6000, y);

        Run(world, 60_000);

        MathUtils.Distance(mob.PositionX, mob.PositionY, x, y).Should().BeLessThanOrEqualTo(LEASH);
        var before = map.Visits;
        Run(world, 60_000);
        map.Visits.Should().Be(before);
    }

    [Fact]
    public void WithoutPlayers_ADeadMonsterLeavesAndItsPlaceFillsOnTime()
    {
        var (world, map, _) = Empty(1, respawnTime: 10, settings: new Dictionary<string, string?> { ["Game:Respawn:Classic"] = "false" });
        using var _w = world;
        var mob = world.Monsters[0];
        Run(world, 60_000);

        mob.Die();
        Run(world, 4900);
        mob.Map.Should().NotBeNull("a corpse stays 5 s");
        Run(world, 200);
        mob.Map.Should().BeNull();
        Run(world, 9700);
        map.Entities.Should().BeEmpty();
        Run(world, 300);

        world.Monsters.Should().ContainSingle().Which.Should().NotBe(mob);
    }

    [Fact]
    public void WithoutPlayers_AHurtMonsterRecovers()
    {
        var (world, _, player) = Empty(1, settings: new Dictionary<string, string?> { ["Game:Battle:MonsterRegen"] = "true" });
        using var _w = world;
        var mob = world.Monsters[0];
        Arrive(world, player, mob.PositionX + 3000, mob.PositionY);
        mob.Damage(player, EDamageType.NORMAL, 100);
        world.World.DespawnEntity(player);
        Run(world, 1000);
        mob.Health.Should().BeLessThan(mob.MaxHealth);

        Run(world, 60_000);

        mob.Health.Should().Be(mob.MaxHealth);
    }

    /// <summary>An item on the ground is visited once and then only waits for its timers</summary>
    [Fact]
    public void AnItemOnTheGround_IsNotVisited_AndStillGoesOnTime()
    {
        using var world = new TickWorld(0, players: 0, spreadMobs: true);
        var map = MapOf(world);
        map.AddGroundItem(new ItemInstance { Id = Guid.NewGuid(), ItemId = 1, Count = 1 }, 50_000, 50_000);
        Run(world, 100);
        map.Entities.Should().ContainSingle();
        map.Visits.Should().Be(1);

        Run(world, 299_000, 100);
        map.Entities.Should().ContainSingle();
        map.Visits.Should().Be(1);
        Run(world, 2000);

        map.Entities.Should().BeEmpty();
    }

    /// <summary>A metin only answers to hits; it is not visited with a player beside it either, and a kill still takes it away on time</summary>
    [Fact]
    public void AMetinIsNotVisited_AndStillDies()
    {
        using var world = new TickWorld(0, players: 0, spreadMobs: true);
        var map = MapOf(world);
        var stone = map.SpawnMonster(44, 500, 500)!;
        Run(world, 100);
        stone.Map.Should().Be(map);
        var before = map.Visits;
        Run(world, 1000);
        map.Visits.Should().Be(before);

        stone.Die();
        Run(world, 5100);

        stone.Map.Should().BeNull();
    }

    /// <summary>A vein of ore (docs/design/items/mining.md) on a map without players: its place's clock brings it, it stands still, and its life's end takes it away</summary>
    [Fact]
    public void AVeinAppears_IsNotVisited_NeverWanders_AndGoesAtItsLifesEnd()
    {
        const uint VEIN = 45, ORE = 1;
        var items = Substitute.For<IItemManager>();
        items.GetItem(ORE).Returns(new ItemData { Id = ORE, Name = "Ore", Size = 1 });
        using var world = new TickWorld(0, players: 0, items: items, spreadMobs: true, configure: s => s.AddSingleton(Substitute.For<INpcTranslationManager>()));
        var monsters = world.Get<IMonsterManager>();
        monsters.GetMonster(VEIN).Returns(new MonsterData { Id = VEIN, Name = "vein", TranslatedName = "Vein", Type = EEntityType.NPC, Hp = 1000 });
        var map = MapOf(world);
        var mining = new MiningService(NullLogger<MiningService>.Instance, world.Get<IOptions<GameOptions>>(), new NullFileProvider(), items, world.Get<EventSystem>());
        mining.Set(new MiningFile
        {
            Ores = [new OreKind { Ore = ORE, Refined = ORE }],
            Places = [new VeinPlace { Id = "hill", Map = map.Name, X = 500, Y = 500, Range = 10, EveryMinSeconds = 3600, EveryMaxSeconds = 3600, LivesMinSeconds = 600, LivesMaxSeconds = 600, Kinds = [new VeinKind { Vein = VEIN, Ore = ORE, Weight = 10 }] }],
        });
        mining.Validate(world.World, monsters);
        Run(world, 3_599_000, 100);
        map.Entities.Should().BeEmpty();
        map.Visits.Should().Be(0);

        Run(world, 2000, 100);

        var vein = world.Monsters.Should().ContainSingle().Subject;
        vein.Vein.Should().NotBeNull();
        vein.AtRest.Should().BeTrue();
        var (x, y, before) = (vein.PositionX, vein.PositionY, map.Visits);
        before.Should().Be(1, "only the visit of its entry");
        Run(world, 595_000, 100);
        (vein.PositionX, vein.PositionY).Should().Be((x, y));
        vein.Map.Should().Be(map);
        map.Visits.Should().Be(before);

        Run(world, 5000, 100);

        vein.Map.Should().BeNull();
        map.Entities.Should().BeEmpty();
        world.LoggedErrors.Should().Be(0);
    }
}
