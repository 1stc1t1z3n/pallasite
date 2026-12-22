using AwesomeAssertions;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Entities;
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
        bool option = true)
    {
        var world = new TickWorld(mobs: 1, players: 1, spreadMobs: true, dice: new Random(1), mobAttack: attack,
            mobAttackSpeed: speed,
            settings: new Dictionary<string, string?> { ["Game:Battle:MobAttackSpeed"] = option ? "true" : "false" });
        var mob = world.Monsters[0];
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
}
