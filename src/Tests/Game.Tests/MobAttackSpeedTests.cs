using AwesomeAssertions;
using Microsoft.Extensions.FileProviders;
using Pallasite.API;
using Pallasite.Game;
using Pallasite.Game.Extensions;
using Pallasite.Game.Skills;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Combat;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Monsters;
using Pallasite.API.Game.Types.Players;
using Pallasite.API.Packets;
using Pallasite.Game.World.Entities;
using Pallasite.Tests;

namespace Game.Tests;

/// <summary>
/// A monster hits at the pace of its attack motion played at its attack speed (the motion's length × 100 / the speed),
/// the time the client takes to show the blow; without a usable motion, or with Game:Battle:MobAttackSpeed off, every
/// 2 s. A stun holds the hits back; a slow is on the movement only.
/// </summary>
public class MobAttackSpeedTests
{
    private const int Seconds = 12;

    private static (TickWorld World, MonsterEntity Mob, FakeConnection Seen) Fight(Animation? attack, short speed = 100,
        bool option = true, int floorMs = 0, EBattleType battle = EBattleType.MELEE, int range = 150)
    {
        var world = new TickWorld(mobs: 1, players: 1, spreadMobs: true, dice: new Random(1), mobAttack: attack,
            mobAttackSpeed: speed,
            // the motion's own pace is under test here: the classic's floor is off unless a test asks for it
            settings: new Dictionary<string, string?>
            {
                ["Game:Battle:MobAttackSpeed"] = option ? "true" : "false",
                ["Game:Battle:MinAttackIntervalMs"] = floorMs.ToString(System.Globalization.CultureInfo.InvariantCulture),
            });
        var mob = world.Monsters[0];
        mob.Proto.BattleType = battle;
        mob.Proto.AttackRange = (ushort)range;
        var player = world.Players[0];
        player.Health = int.MaxValue;
        player.Move(mob.PositionX + 100, mob.PositionY); // inside its reach (150): it hits without walking
        world.Tick(10);
        var seen = world.Connections[0];
        seen.Packets = [];
        mob.Target = player;
        return (world, mob, seen);
    }

    private static int Hits(TickWorld world, MonsterEntity mob, FakeConnection seen, int ms)
    {
        var before = Count(mob, seen);
        for (var i = 0; i < ms; i += 10) world.Tick(10);
        return Count(mob, seen) - before;
    }

    private static int Count(MonsterEntity mob, FakeConnection seen) => seen.Packets!.Count(p =>
        p is CharacterMoveOut { MovementType: CharacterMovementType.ATTACK } m && m.Vid == mob.Vid);

    [Theory]
    [InlineData(1.0f, 200, 500)] // a quick one: a 1 s motion played twice as fast
    [InlineData(1.5f, 50, 3000)] // a slow one: 1.5 s at half speed
    [InlineData(1.066667f, 100, 1067)] // the wolf of the realm data
    public void ItHits_AtItsMotionsPace(float motion, short speed, int intervalMs)
    {
        var (world, mob, seen) = Fight(new Animation(motion, 0, 0, 0), speed);
        using var _w = world;

        mob.AttackInterval.TotalMilliseconds.Should().BeApproximately(intervalMs, 1);
        // the first hit at once, then one each interval
        Hits(world, mob, seen, Seconds * 1000).Should().Be(Seconds * 1000 / intervalMs + 1);
    }

    [Theory]
    [InlineData(0.1f, 250, 250)] // 0.04 s: a hit every tick
    [InlineData(20f, 100, 5000)] // 20 s: next to never
    public void ATimeOutOfBounds_IsKeptAtTheNearestBound(float motion, short speed, int intervalMs)
    {
        var (world, mob, seen) = Fight(new Animation(motion, 0, 0, 0), speed);
        using var _w = world;

        mob.AttackInterval.Should().Be(TimeSpan.FromMilliseconds(intervalMs));
        Hits(world, mob, seen, Seconds * 1000).Should().Be(Seconds * 1000 / intervalMs + 1);
    }

    /// <summary>After a stall the countdown owes many hits: one comes, then the pace again</summary>
    [Fact]
    public void AfterAStall_OneHit_NotABurst()
    {
        var (world, mob, seen) = Fight(new Animation(1, 0, 0, 0), 200); // every 0.5 s
        using var _w = world;
        Hits(world, mob, seen, 10).Should().Be(1);

        var before = Count(mob, seen);
        world.Tick(10_000);
        (Count(mob, seen) - before).Should().Be(1, "one tick of 10 s: one hit");
        Hits(world, mob, seen, 490).Should().Be(0, "the next a whole interval later");
        Hits(world, mob, seen, 10).Should().Be(1);
    }

    [Theory]
    [InlineData(100)]
    [InlineData(0)] // no speed in the data: the motion would last forever
    public void WithoutAUsableMotion_ItHitsEvery2s(short speed)
    {
        var (world, mob, seen) = Fight(speed == 0 ? new Animation(1, 0, 0, 0) : null, speed);
        using var _w = world;

        mob.AttackInterval.Should().Be(TimeSpan.FromSeconds(2));
        Hits(world, mob, seen, Seconds * 1000).Should().Be(Seconds / 2 + 1);
    }

    /// <summary>The classic's wait: the longer of 2 s scaled by the attack speed and the attack motion (which the speed does not scale)</summary>
    [Theory]
    [InlineData(0.5f, 100, 2000)] // a short motion waits the floor
    [InlineData(3.0f, 100, 3000)] // a long one, its length
    [InlineData(0.5f, 200, 1000)] // the attack speed shortens the floor
    [InlineData(1.5f, 200, 1500)] // ... and not the motion: 1.5 s over the 1 s floor
    [InlineData(4.0f, 200, 4000)]
    [InlineData(0.5f, 150, 1333)]
    [InlineData(0.5f, 60, 2800)] // under 100: 2000 x (200 - 60) / 100, not 3333
    [InlineData(0.5f, 50, 3000)]
    [InlineData(0.5f, 1000, 800)] // the speed is limited to 250: 2000 x 100 / 250
    [InlineData(9.0f, 100, 5000)] // a bad file is kept at 5 s
    public void TheFloor_IsTheClassics(float motion, short speed, int intervalMs)
    {
        var (world, mob, seen) = Fight(new Animation(motion, 0, 0, 0), speed, floorMs: 2000);
        using var _w = world;

        mob.AttackInterval.TotalMilliseconds.Should().BeApproximately(intervalMs, 1);
        Hits(world, mob, seen, Seconds * 1000).Should().Be(Seconds * 1000 / intervalMs + 1);
    }

    [Theory]
    [InlineData(EBattleType.RANGE, 600)] // an archer
    [InlineData(EBattleType.MAGIC, 600)]
    [InlineData(EBattleType.MELEE, 150)]
    [InlineData(EBattleType.POWER, 150)] // the stronger ranks of melee, a boss among them
    public void EveryBattleType_WaitsTheFloor(EBattleType battle, int range)
    {
        var (world, mob, seen) = Fight(new Animation(0.5f, 0, 0, 0), 100, floorMs: 2000, battle: battle, range: range);
        using var _w = world;
        // every kind of monster alike: the first at once, then one each 2 s
        Hits(world, mob, seen, Seconds * 1000).Should().Be(Seconds / 2 + 1);
    }

    [Fact]
    public void AStrongRank_WaitsTheFloorToo()
    {
        var (world, mob, seen) = Fight(new Animation(0.5f, 0, 0, 0), 100, floorMs: 2000);
        using var _w = world;
        mob.Proto.Rank = (byte)EMonsterLevel.BOSS;
        mob.IsBoss.Should().BeTrue();

        Hits(world, mob, seen, Seconds * 1000).Should().Be(Seconds / 2 + 1);
    }

    /// <summary>The wait runs by the clock from the last blow, also while the monster walks: on arriving it hits at once if the time is up</summary>
    [Fact]
    public void TheWaitRunsWhileItWalks_SoItHitsAtOnceOnArriving()
    {
        var (world, mob, seen) = Fight(new Animation(0.5f, 0, 0, 0), 100, floorMs: 2000);
        using var _w = world;
        var player = world.Players[0];
        Hits(world, mob, seen, 10).Should().Be(1, "the first at once");

        player.Move(mob.PositionX + 1500, mob.PositionY); // far: it walks
        var walked = 0;
        for (; walked < 20_000 && mob.DistanceTo(player) > 150; walked += 10) world.Tick(10);
        walked.Should().BeGreaterThan(2100, "the walk is longer than the wait, or the test says nothing");

        Hits(world, mob, seen, 100).Should().BeGreaterThan(0, "no new wait of 2 s after arriving");
    }

    /// <summary>A stunned monster does not run, but the wait does: a stun longer than the wait, then a blow at once</summary>
    [Fact]
    public void TheWaitRunsInAStun_SoItHitsAtOnceAfterIt()
    {
        var (world, mob, seen) = Fight(new Animation(0.5f, 0, 0, 0), 100, floorMs: 2000);
        using var _w = world;
        Hits(world, mob, seen, 10).Should().Be(1, "the first at once");

        mob.StartStun(TimeSpan.FromSeconds(3));
        Hits(world, mob, seen, 2900).Should().Be(0, "stunned");
        Hits(world, mob, seen, 200).Should().Be(1, "the 2 s were up during the stun: a blow at once when it ends");
    }

    [Fact]
    public void WithTheFloorAtZero_OnlyTheMotionCounts()
    {
        var (world, mob, seen) = Fight(new Animation(0.5f, 0, 0, 0), 100, floorMs: 0);
        using var _w = world;

        mob.AttackInterval.TotalMilliseconds.Should().BeApproximately(500, 1);
        Hits(world, mob, seen, Seconds * 1000).Should().Be(Seconds * 2 + 1);
    }

    [Fact]
    public void ASlow_LeavesTheFloorAsItIs()
    {
        var (world, mob, seen) = Fight(new Animation(0.5f, 0, 0, 0), 100, floorMs: 2000);
        using var _w = world;
        mob.StartSlow(TimeSpan.FromSeconds(30), 30);

        Hits(world, mob, seen, Seconds * 1000).Should().Be(Seconds / 2 + 1, "a slow takes movement speed only");
    }

    [Fact]
    public void WithTheOptionOff_EveryMonsterHitsEvery2s()
    {
        var (world, mob, seen) = Fight(new Animation(1, 0, 0, 0), 200, option: false);
        using var _w = world;

        Hits(world, mob, seen, Seconds * 1000).Should().Be(Seconds / 2 + 1);
    }

    [Fact]
    public void AStun_HoldsItsHitsBack()
    {
        var (world, mob, seen) = Fight(new Animation(1, 0, 0, 0), 200);
        using var _w = world;
        Hits(world, mob, seen, 1000).Should().Be(2 + 1);

        mob.StartStun(TimeSpan.FromSeconds(3));
        Hits(world, mob, seen, 2900).Should().Be(0, "stunned");
        Hits(world, mob, seen, 1100).Should().BeInRange(1, 3, "it hits again at its pace");
    }

    [Fact]
    public void ASlow_LeavesItsHitsAtTheirPace()
    {
        var (world, mob, seen) = Fight(new Animation(1, 0, 0, 0), 200);
        using var _w = world;

        mob.StartSlow(TimeSpan.FromSeconds(30), 30);
        mob.IsSlowed.Should().BeTrue();
        Hits(world, mob, seen, Seconds * 1000).Should().Be(Seconds * 2 + 1, "a slow takes movement speed only");
    }

    /// <summary>After a boss's skill the next normal hit comes an attack interval later (here 0.5 s), not a fixed 2 s</summary>
    [Fact]
    public async Task AfterASkill_TheNextNormalHit_WaitsTheMonstersOwnIntervalAsync()
    {
        var root = Directory.CreateTempSubdirectory("qc-mob-skill-interval-");
        await File.WriteAllTextAsync(Path.Combine(root.FullName, "skilltable.txt"),
            "900\tCrush\t1\t1\t1\t0\tNONE\t-5*k*atk\t0\t0\t0\t4\t-5*k*atk\t0\tATTACK,SPLASH,USE_MELEE_DAMAGE\t\tNONE\t0\t0\t\t0\t0\tMELEE\t0\t1\t0\t300\n",
            TestContext.Current.CancellationToken);
        using var files = new PhysicalFileProvider(root.FullName);
        using var world = new TickWorld(mobs: 1, players: 1, spreadMobs: true, dice: new Random(1), mobAttack: new Animation(1, 0, 0, 0),
            mobAttackSpeed: 200, data: files,
            settings: new Dictionary<string, string?> { ["Game:Battle:MobAttackSpeed"] = "true", ["Game:Battle:MinAttackIntervalMs"] = "0" });
        await ((SkillManager)world.Get<ISkillManager>()).LoadAsync(TestContext.Current.CancellationToken);
        var mob = world.Monsters[0];
        mob.Skills = new MonsterSkillCaster(mob, world.Get<ISkillManager>().GetMonsterSkill(900)!, 27,
            new MonsterSkillRow { FirstUseMinSeconds = 0, FirstUseMaxSeconds = 0 }, new MonsterSkillsOptions(), motionHit: null);
        var player = world.Players[0];
        player.Health = int.MaxValue;
        player.Move(mob.PositionX + 100, mob.PositionY);
        world.Tick(10);
        var seen = world.Connections[0];
        seen.Packets = [];
        mob.Target = player;

        // the skill is cast at once (0.6 s of warning) and lands; the next normal hit is 0.5 s later, about 1.1 s in
        mob.AttackInterval.TotalMilliseconds.Should().BeApproximately(500, 1);
        Hits(world, mob, seen, 1400).Should().Be(1, "the first normal hit comes an interval after the skill, not 2 s");
        seen.Packets!.OfType<CharacterMoveOut>().Count(p => p.MovementType == CharacterMovementType.MOB_SKILL).Should().Be(1);
        root.Delete(true);
    }
}
