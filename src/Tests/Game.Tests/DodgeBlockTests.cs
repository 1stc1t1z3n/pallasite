using AwesomeAssertions;
using Pallasite.API.Game.Types.Combat;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Packets;
using Pallasite.Game.World.Entities;
using Pallasite.Tests;

namespace Game.Tests;

/// <summary>
/// S2-37: block and dodge, and the effect of a critical or a penetration, as docs/design/dodge-and-block.md says.
/// A monster hits a player (no PvP rule in the way); a player hits a monster for the effects.
/// </summary>
public class DodgeBlockTests
{
    private const int HIT = 50;

    private static (TickWorld World, MonsterEntity Mob, PlayerEntity Player) Fight()
    {
        var world = new TickWorld(mobs: 1, players: 2);
        var mob = (MonsterEntity)world.AnyMonster;
        var player = world.Players[0];
        CombatTickTests.NextTo(mob, player);
        mob.Health = 1_000_000_000;
        player.Health = 1_000_000_000;
        world.Tick(); // the nearby lists
        foreach (var c in world.Connections) c.Packets = [];
        return (world, mob, player);
    }

    private static DamageInfo LastDamage(TickWorld world) =>
        world.Connections[0].Packets!.OfType<DamageInfo>().Last();

    /// <summary>Which hit each point stops, with both at 100 %: block the normal melee hit, dodge the normal arrow,
    /// nothing a skill or a tick</summary>
    [Theory]
    [InlineData(EDamageType.NORMAL, EApplyType.BLOCK, EDamageFlags.BLOCKED)]
    [InlineData(EDamageType.NORMAL_RANGE, EApplyType.DODGE, EDamageFlags.DODGE)]
    [InlineData(EDamageType.NORMAL, EApplyType.DODGE, EDamageFlags.NORMAL)]
    [InlineData(EDamageType.NORMAL_RANGE, EApplyType.BLOCK, EDamageFlags.NORMAL)]
    [InlineData(EDamageType.MELEE, EApplyType.BLOCK, EDamageFlags.NORMAL)]
    [InlineData(EDamageType.RANGE, EApplyType.DODGE, EDamageFlags.NORMAL)]
    [InlineData(EDamageType.MAGIC, EApplyType.BLOCK, EDamageFlags.NORMAL)]
    [InlineData(EDamageType.MAGIC, EApplyType.DODGE, EDamageFlags.NORMAL)]
    [InlineData(EDamageType.POISON, EApplyType.BLOCK, EDamageFlags.POISON)]
    public void APoint_StopsOnlyItsKindOfHit(EDamageType type, EApplyType point, EDamageFlags shown)
    {
        var (world, mob, player) = Fight();
        using var _ = world;
        player.AddAffect(1, point, 100, 0, -1, 0, isPassive: true); // read as 50 (BonusCaps), so the roll is fixed at 1
        player.Random = new FixedRandom((min, _) => min);
        var health = player.Health;

        var dealt = player.Damage(mob, type, HIT);

        var missed = shown is EDamageFlags.BLOCKED or EDamageFlags.DODGE;
        dealt.Should().Be(missed ? 0 : HIT);
        player.Health.Should().Be(missed ? health : health - HIT);
        var info = LastDamage(world);
        info.DamageFlags.Should().Be(shown);
        info.Damage.Should().Be(missed ? 0 : HIT);
    }

    /// <summary>The chance is the point: a roll of 1 to 100 at or below it misses</summary>
    [Theory]
    [InlineData(30, 30, true)]
    [InlineData(30, 31, false)]
    [InlineData(1, 1, true)]
    [InlineData(99, 100, false)]
    [InlineData(150, 50, true)] // the point is capped at 50 % (BonusCaps)
    [InlineData(150, 51, false)]
    [InlineData(150, 100, false)]
    public void TheRoll_AtOrBelowThePoint_Misses(int point, int roll, bool missed)
    {
        var (world, mob, player) = Fight();
        using var _ = world;
        player.AddAffect(1, EApplyType.BLOCK, point, 0, -1, 0, isPassive: true);
        player.Random = new FixedRandom((min, max) => min == 1 && max == 101 ? roll : min);

        player.Damage(mob, EDamageType.NORMAL, HIT).Should().Be(missed ? 0 : HIT);
    }

    [Fact]
    public void WithoutThePoint_NothingIsRolled()
    {
        var (world, mob, player) = Fight();
        using var _ = world;
        player.Random = new FixedRandom((_, _) => throw new InvalidOperationException("rolled"));

        player.Damage(mob, EDamageType.NORMAL, HIT).Should().Be(HIT);
        player.Damage(mob, EDamageType.NORMAL_RANGE, HIT).Should().Be(HIT);
    }

    /// <summary>A dodged hit rolls nothing after it: before, a dodged arrow of 0 could still pierce for the defence</summary>
    [Fact]
    public void AMiss_RollsNoCriticalNorPenetration()
    {
        var (world, mob, player) = Fight();
        using var _ = world;
        player.AddAffect(1, EApplyType.DODGE, 100, 0, -1, 0, isPassive: true);
        player.Random = FixedRandom.Lowest; // every chance hits

        player.Damage(mob, EDamageType.NORMAL_RANGE, HIT).Should().Be(0);

        world.Connections[0].Packets!.OfType<SpecialEffect>().Should().BeEmpty();
        LastDamage(world).DamageFlags.Should().Be(EDamageFlags.DODGE);
    }

    /// <summary>A critical and a penetration each send their effect on the victim, to the players in view</summary>
    [Fact]
    public void CriticalAndPenetration_SendTheirEffects()
    {
        var (world, mob, player) = Fight();
        using var _ = world;
        player.AddAffect(1, EApplyType.CRITICAL_PCT, 100, 0, -1, 0, isPassive: true);
        player.AddAffect(2, EApplyType.PENETRATE_PCT, 100, 0, -1, 0, isPassive: true);
        mob.Random = FixedRandom.Lowest;

        mob.Damage(player, EDamageType.NORMAL, HIT);

        LastDamage(world).DamageFlags.Should()
            .Be(EDamageFlags.NORMAL | EDamageFlags.CRITICAL | EDamageFlags.PIERCING);
        foreach (var connection in world.Connections)
        {
            connection.Packets!.OfType<SpecialEffect>().Select(e => (e.Effect, e.Vid)).Should()
                .Equal((ESpecialEffect.CRITICAL, mob.Vid), (ESpecialEffect.PENETRATE, mob.Vid));
        }
    }

    [Fact]
    public void AnOrdinaryHit_SendsNoEffect()
    {
        var (world, mob, player) = Fight();
        using var _ = world;

        mob.Damage(player, EDamageType.NORMAL, HIT);

        world.Connections[0].Packets!.OfType<SpecialEffect>().Should().BeEmpty();
        LastDamage(world).DamageFlags.Should().Be(EDamageFlags.NORMAL);
    }
}
