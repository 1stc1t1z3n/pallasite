using AwesomeAssertions;
using Pallasite.API;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Combat;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Items;
using Pallasite.Game.Extensions;
using Pallasite.Game.World;
using Pallasite.Game.World.AI;
using Pallasite.Game.World.Entities;
using Pallasite.Tests;

namespace Game.Tests;

/// <summary>
/// Who a monster fights when several hit it (Game:Battle:Aggro): a weight for each, apart from the damage that shares
/// the drops. The target is held 3 s after it is set; then another takes it by going over the highest weight of the
/// fight, or when the target runs: while the monster goes after it, its weight falls 25 times a second by its level
/// / 3 + 1 (1 at level 1), and the heaviest near one who is over it takes the monster
/// </summary>
public class MonsterAggroTests
{
    private static void Run(TickWorld world, int ms, int tick = 10)
    {
        for (var i = 0; i < ms; i += tick) world.Tick(tick);
    }

    /// <summary>The monsters stand by the two players, inside their reach: they fight without moving</summary>
    private static TickWorld World(int mobs = 1, int players = 2, Func<Coordinates, EMapAttributes>? ground = null)
    {
        var world = new TickWorld(mobs: mobs, players: players, spreadMobs: true, dice: new Random(1), ground: ground);
        var first = world.Monsters[0];
        foreach (var p in world.Players)
        {
            p.Health = int.MaxValue;
            p.Player.Level = 1;
            p.Move(first.PositionX + 100, first.PositionY);
        }

        foreach (var mob in world.Monsters)
        {
            ((SimpleBehaviour)mob.Behaviour!).IsAggressive = false;
            mob.Health = long.MaxValue / 2;
            mob.Move(first.PositionX, first.PositionY);
        }

        Run(world, 20);
        return world;
    }

    private static double WeightOf(MonsterEntity mob, PlayerEntity player) =>
        ((SimpleBehaviour)mob.Behaviour!).WeightOf(player.Vid);

    /// <summary>The target keeps 2000 ahead of the monster, which goes after it all the time</summary>
    private static void Chase(TickWorld world, MonsterEntity mob, PlayerEntity runner, int ms, int tick = 10)
    {
        for (var i = 0; i < ms; i += tick)
        {
            runner.Move(mob.PositionX + 2000, mob.PositionY);
            world.Tick(tick);
        }
    }

    [Fact]
    public void ASecondPlayersHit_WithinTheHold_ChangesNothing()
    {
        using var world = World();
        var (mob, a, b) = (world.Monsters[0], world.Players[0], world.Players[1]);
        mob.Damage(a, EDamageType.NORMAL, 100);
        Run(world, 1000);

        mob.Damage(b, EDamageType.NORMAL, 10_000);

        mob.Target.Should().Be(a);
        Run(world, 1500);
        mob.Target.Should().Be(a, "2.5 s after A became the target");
    }

    [Fact]
    public void EqualDamageFromBoth_NeverChangesIt()
    {
        using var world = World();
        var (mob, a, b) = (world.Monsters[0], world.Players[0], world.Players[1]);
        for (var i = 0; i < 24; i++)
        {
            mob.Damage(a, EDamageType.NORMAL, 100);
            mob.Damage(b, EDamageType.NORMAL, 100);
            Run(world, 500);
            mob.Target.Should().Be(a, "at {0} ms", (i + 1) * 500);
        }
    }

    /// <summary>B did 300 against A's 100 in the hold; once it is over, B's next hit goes over the highest and takes it</summary>
    [Fact]
    public void OneWhoDoesClearlyMore_TakesItAfterTheHold()
    {
        using var world = World();
        var (mob, a, b) = (world.Monsters[0], world.Players[0], world.Players[1]);
        mob.Damage(a, EDamageType.NORMAL, 100);
        mob.Damage(b, EDamageType.NORMAL, 300);

        Run(world, 2900);
        mob.Damage(b, EDamageType.NORMAL, 1);
        mob.Target.Should().Be(a, "still in the 3 s");
        Run(world, 200);
        mob.Damage(b, EDamageType.NORMAL, 1);
        mob.Target.Should().Be(b);
    }

    /// <summary>The target stops hitting: it keeps the monster until another goes over the highest weight</summary>
    [Fact]
    public void TheTargetWhoStopsHitting_KeepsItUntilAnotherGoesOverTheHighest()
    {
        using var world = World();
        var (mob, a, b) = (world.Monsters[0], world.Players[0], world.Players[1]);
        mob.Damage(a, EDamageType.NORMAL, 100);
        Run(world, 3500);

        mob.Damage(b, EDamageType.NORMAL, 100);
        mob.Target.Should().Be(a, "100 is not over 100");
        mob.Damage(b, EDamageType.NORMAL, 1);
        mob.Target.Should().Be(b);
    }

    [Fact]
    public void StandingAndFighting_NothingFalls()
    {
        using var world = World();
        var (mob, a) = (world.Monsters[0], world.Players[0]);
        mob.Damage(a, EDamageType.NORMAL, 100);

        Run(world, 12_000);

        mob.Target.Should().Be(a);
        mob.State.Should().NotBe(EEntityState.MOVING);
        WeightOf(mob, a).Should().Be(100);
    }

    /// <summary>The life a steal takes on top of a hit is not part of the hit for the aggression: the weight is the damage</summary>
    [Fact]
    public void TheLifeStolenOnTopOfAHit_IsNotCountedForTheAggression()
    {
        using var world = World();
        var (mob, a) = (world.Monsters[0], world.Players[0]);
        a.Random = FixedRandom.Lowest; // the one hit in ten that steals
        a.AddAffect(9000, EApplyType.STEAL_HP, 30, 0, 3600, 0);
        var before = mob.Health;

        mob.Damage(a, EDamageType.NORMAL, 100);

        (before - mob.Health).Should().Be(130, "the damage and the 30 % taken on top");
        WeightOf(mob, a).Should().Be(100);
    }

    /// <summary>A second of chase takes 25 x (level / 3 + 1), whatever the tick rate</summary>
    [Theory]
    [InlineData(10)]
    [InlineData(25)]
    [InlineData(100)]
    public void ASecondOfChase_TakesTheSameSum_AtAnyTickRate(int ticksPerSecond)
    {
        using var world = World();
        var (mob, a) = (world.Monsters[0], world.Players[0]);
        a.Player.Level = 10;
        mob.Damage(a, EDamageType.NORMAL, 1000);
        var tick = 1000 / ticksPerSecond;
        Chase(world, mob, a, tick, tick);
        mob.State.Should().Be(EEntityState.MOVING);
        var before = WeightOf(mob, a);

        Chase(world, mob, a, 1000, tick);

        (before - WeightOf(mob, a)).Should().Be(25 * (10 / 3 + 1));
    }

    [Fact]
    public void ARunner_LosesItToAnotherWhoHitIt()
    {
        using var world = World();
        var (mob, a, b) = (world.Monsters[0], world.Players[0], world.Players[1]);
        mob.Damage(a, EDamageType.NORMAL, 100);
        mob.Damage(b, EDamageType.NORMAL, 90);

        Chase(world, mob, a, 2900);
        mob.Target.Should().Be(a, "held for 3 s");
        Chase(world, mob, a, 200);

        mob.Target.Should().Be(b, "A fell under 90 and B is near");
    }

    [Fact]
    public void ARunner_KeepsIt_WhenNobodyElseHitIt()
    {
        using var world = World();
        var (mob, a) = (world.Monsters[0], world.Players[0]);
        mob.Damage(a, EDamageType.NORMAL, 100);

        Chase(world, mob, a, 6000);

        mob.Target.Should().Be(a);
        WeightOf(mob, a).Should().Be(0, "it never falls under 0");
    }

    [Fact]
    public void ARunner_KeepsIt_FromOneTooFar()
    {
        using var world = World();
        var (mob, a, b) = (world.Monsters[0], world.Players[0], world.Players[1]);
        mob.Damage(a, EDamageType.NORMAL, 100);
        mob.Damage(b, EDamageType.NORMAL, 90);
        b.Move(mob.PositionX - 6000, mob.PositionY);

        Chase(world, mob, a, 4000);

        mob.Target.Should().Be(a);
    }

    /// <summary>After the hold, against A's 100: B's 90 with a bow or magic is 108, a skill at a distance 135</summary>
    [Theory]
    [InlineData(EDamageType.NORMAL, false)]
    [InlineData(EDamageType.MELEE, false)]
    [InlineData(EDamageType.NORMAL_RANGE, true)]
    [InlineData(EDamageType.MAGIC, true)]
    [InlineData(EDamageType.RANGE, true)]
    public void BowsAndMagic_WeighMore(EDamageType kind, bool takesIt)
    {
        using var world = World();
        var (mob, a, b) = (world.Monsters[0], world.Players[0], world.Players[1]);
        mob.Damage(a, EDamageType.NORMAL, 100);
        Run(world, 3500);

        mob.Damage(b, kind, 90);

        mob.Target.Should().Be(takesIt ? b : a);
    }

    /// <summary>
    /// A hits a member for 300 (the others get 100), B the leader for 240 (the others get 120). After the hold, B's
    /// hit of 3 on the leader (1.5 to the others) goes over the highest of the leader (240) and of the third member
    /// (120), not of the one A hit (300)
    /// </summary>
    [Fact]
    public void InAGroup_TheLeaderSharesHalf_AnotherAThird()
    {
        using var world = World(mobs: 3);
        var group = new MonsterGroup();
        foreach (var mob in world.Monsters) ((Map)mob.Map!).Join(group, mob);
        var (leader, hit, third) = (world.Monsters[0], world.Monsters[1], world.Monsters[2]);
        var (a, b) = (world.Players[0], world.Players[1]);

        hit.Damage(a, EDamageType.NORMAL, 300);
        leader.Damage(b, EDamageType.NORMAL, 240);
        (WeightOf(third, a), WeightOf(third, b), WeightOf(hit, b)).Should().Be((100, 120, 120));
        third.Target.Should().Be(a, "the share made A its target");
        Run(world, 3500);

        leader.Damage(b, EDamageType.NORMAL, 3);

        third.Target.Should().Be(b);
        hit.Target.Should().Be(a);
        leader.Target.Should().Be(b);
    }

    /// <summary>Both leave the map: nothing of the fight stays, and the monster falls asleep again</summary>
    [Fact]
    public void AfterTheFight_ItSleepsAgain()
    {
        using var world = World();
        var (mob, a, b) = (world.Monsters[0], world.Players[0], world.Players[1]);
        mob.Damage(a, EDamageType.NORMAL, 100);
        mob.Damage(b, EDamageType.NORMAL, 50);

        a.Map!.World.DespawnEntity(a);
        b.Map!.World.DespawnEntity(b);
        Run(world, 40_000);

        mob.Target.Should().BeNull();
        WeightOf(mob, b).Should().Be(0);
        mob.Asleep.Should().BeTrue();
    }

    /// <summary>C reached 1000 and left: B takes the monster by going over the highest of those left (A's 100)</summary>
    [Fact]
    public void TheHolderOfTheHighestLeaves_AnotherTakesItAtHisOwnWeight()
    {
        using var world = World(players: 3);
        var (mob, a, b, c) = (world.Monsters[0], world.Players[0], world.Players[1], world.Players[2]);
        mob.Damage(a, EDamageType.NORMAL, 100);
        mob.Damage(c, EDamageType.NORMAL, 1000);
        c.Map!.World.DespawnEntity(c);
        Run(world, 3500);

        mob.Damage(b, EDamageType.NORMAL, 150);

        mob.Target.Should().Be(b);
    }

    /// <summary>A stands where the monster cannot go (a wall): his weight falls as in a chase, and B, near, takes it</summary>
    [Fact]
    public void ATargetOutOfReach_LosesIt()
    {
        var wall = int.MaxValue;
        using var world = World(ground: at => at.X >= (uint)wall ? EMapAttributes.BLOCK : EMapAttributes.NONE);
        var (mob, a, b) = (world.Monsters[0], world.Players[0], world.Players[1]);
        a.Move(mob.PositionX + 1000, mob.PositionY);
        wall = mob.PositionX + 300; // after: a move onto a wall is refused
        mob.Damage(a, EDamageType.NORMAL, 100);
        mob.Damage(b, EDamageType.NORMAL, 90);

        Run(world, 2900);
        mob.State.Should().NotBe(EEntityState.MOVING, "it has no way to him");
        mob.Target.Should().Be(a, "held for 3 s");
        Run(world, 200);

        mob.Target.Should().Be(b);
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(0)]
    [InlineData(-1)]
    public void AFactor_IsFiniteAndAboveZero(double factor)
    {
        new AggroOptions { MagicFactor = factor }.IsValid.Should().BeFalse();
        new AggroOptions { TargetFactor = factor }.IsValid.Should().BeFalse();
        new AggroOptions().IsValid.Should().BeTrue();
    }

    /// <summary>A monster takes a copy at its start: a later change of the object, or numbers that are not valid, do not reach the tick</summary>
    [Fact]
    public void TheMonster_KeepsACopyOfTheNumbers()
    {
        var options = new AggroOptions { StepMs = 80 };
        var copy = options.Snapshot();
        options.StepMs = 0;

        copy.Should().NotBeSameAs(options);
        copy.StepMs.Should().Be(80);
        options.Snapshot().StepMs.Should().Be(new AggroOptions().StepMs, "not valid: the defaults");
    }

    [Fact]
    public void TheDropsStillGoByTheDamage()
    {
        using var world = World();
        var (mob, a, b) = (world.Monsters[0], world.Players[0], world.Players[1]);
        mob.Damage(a, EDamageType.NORMAL, 100);
        mob.Damage(b, EDamageType.NORMAL, 10_000);

        mob.Target.Should().Be(a);
        mob.DropOwner().Should().Be(b);
    }
}
