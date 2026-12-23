using AwesomeAssertions;
using Pallasite.API.Game.Types.Combat;
using Pallasite.Game.World;
using Pallasite.Game.World.AI;
using Pallasite.Game.World.Entities;
using Pallasite.Tests;

namespace Game.Tests;

/// <summary>
/// Who a monster fights when several hit it (Game:Battle:Aggro): a weight for each, apart from the damage that shares
/// the drops. The target is held 3 s after it is set; then another takes it by going over the highest weight of the
/// fight, or when the target's weight, falling at each step (1 a second at level 1), goes under his
/// </summary>
public class MonsterAggroTests
{
    private static void Run(TickWorld world, int ms)
    {
        for (var i = 0; i < ms; i += 10) world.Tick(10);
    }

    private static TickWorld World(int mobs = 1)
    {
        var world = new TickWorld(mobs: mobs, players: 2, spreadMobs: true, dice: new Random(1));
        foreach (var mob in world.Monsters)
        {
            ((SimpleBehaviour)mob.Behaviour!).IsAggressive = false;
            mob.Health = long.MaxValue / 2;
        }

        var first = world.Monsters[0];
        foreach (var p in world.Players)
        {
            p.Health = int.MaxValue;
            p.Player.Level = 1;
            p.Move(first.PositionX + 150, first.PositionY);
        }

        Run(world, 20);
        return world;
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

    [Fact]
    public void OneWhoDoesClearlyMore_TakesItAfterTheHold()
    {
        using var world = World();
        var (mob, a, b) = (world.Monsters[0], world.Players[0], world.Players[1]);
        mob.Damage(a, EDamageType.NORMAL, 100);
        mob.Damage(b, EDamageType.NORMAL, 300);

        Run(world, 2900);
        mob.Target.Should().Be(a);
        Run(world, 1200);
        mob.Target.Should().Be(b, "the first step after the 3 s");
    }

    [Fact]
    public void TheTargetWhoStopsHitting_LosesIt()
    {
        using var world = World();
        var (mob, a, b) = (world.Monsters[0], world.Players[0], world.Players[1]);
        mob.Damage(a, EDamageType.NORMAL, 100);
        mob.Damage(b, EDamageType.NORMAL, 95);

        Run(world, 4500);
        mob.Target.Should().Be(a, "100 less 1 a second is still over 95");
        Run(world, 3000);
        mob.Target.Should().Be(b, "under 95 after 6 steps");
    }

    /// <summary>B's 90 against A's 100, falling 1 a second: a bow and magic make it 108, a skill at a distance 135</summary>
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
        mob.Damage(b, kind, 90);

        Run(world, 4500);

        mob.Target.Should().Be(takesIt ? b : a);
    }

    /// <summary>
    /// A hits a member for 300 (the others get 100), B the leader for 240 (the others get 120). The third member goes to
    /// B; the one A hit stays with him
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
        third.Target.Should().Be(a, "the share made A its target, held");

        Run(world, 4500);

        third.Target.Should().Be(b);
        hit.Target.Should().Be(a);
        leader.Target.Should().Be(b);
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
