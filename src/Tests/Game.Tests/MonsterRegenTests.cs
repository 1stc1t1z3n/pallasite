using AwesomeAssertions;
using Pallasite.API.Game.Types.Combat;
using Pallasite.API.Game.Types.Entities;
using Pallasite.Game.World.Entities;
using Pallasite.Tests;

namespace Game.Tests;

/// <summary>
/// Monsters recover life out of combat (docs/design/monster-regeneration.md): the test monster has 1000 life, 5 % every 3 s.
/// The monster's part of the tick is called by hand (<c>RegenTick</c>), so its AI does not answer the hits.
/// </summary>
public class MonsterRegenTests
{
    private static TickWorld World(bool on = true, bool stones = false) =>
        new(mobs: 1, players: 2, settings: new Dictionary<string, string?>
        {
            ["Game:Battle:MonsterRegen"] = on ? "true" : "false", ["Game:Battle:MonsterRegenStones"] = stones ? "true" : "false",
        });

    private static (MonsterEntity Mob, PlayerEntity A, PlayerEntity B) Hurt(TickWorld world, int damage = 500)
    {
        var mob = (MonsterEntity)world.AnyMonster;
        var (a, b) = (world.Players[0], world.Players[1]);
        (a.Player.Id, b.Player.Id) = (1, 2); // the world gives them all id 0: one line for both
        mob.Damage(a, EDamageType.NORMAL, damage);
        return (mob, a, b);
    }

    /// <summary>Seconds of game time, a second a step, the map's call for the monster each time</summary>
    private static void Pass(TickWorld world, MonsterEntity mob, int seconds)
    {
        for (var i = 0; i < seconds; i++) mob.RegenTick(world.NextContext(1000));
    }

    [Fact]
    public void Off_NothingRecovers_AndNothingIsListed()
    {
        using var world = World(on: false);
        var (mob, _, _) = Hurt(world);

        Pass(world, mob, 100);

        mob.Health.Should().Be(500);
        mob.HurtListed.Should().BeFalse();
    }

    [Fact]
    public void OutOfCombat_RecoversItsPercentage_EveryDelay_AfterTheIdleTime()
    {
        using var world = World();
        var (mob, _, _) = Hurt(world);
        mob.RegenTick(world.NextContext(0)); // the first look: the hit starts the count

        Pass(world, mob, 9);
        mob.Health.Should().Be(500, "9 s since the hit: still in combat");

        Pass(world, mob, 1);
        mob.Health.Should().Be(550, "10 s: the first 5 % of 1000");

        Pass(world, mob, 2);
        mob.Health.Should().Be(550, "the next one is 3 s later");
        Pass(world, mob, 1);
        mob.Health.Should().Be(600);
    }

    [Fact]
    public void AHit_AndAHitDealtByTheMonster_StartTheCountAgain()
    {
        using var world = World();
        var (mob, a, _) = Hurt(world);
        mob.RegenTick(world.NextContext(0));
        Pass(world, mob, 8);

        mob.Damage(a, EDamageType.NORMAL, 1); // a hit taken
        Pass(world, mob, 9);
        mob.Health.Should().Be(499, "10 s again from the second hit");

        a.Health = int.MaxValue;
        mob.NoteFight(); // a hit dealt
        Pass(world, mob, 9);
        mob.Health.Should().Be(499);

        Pass(world, mob, 2);
        mob.Health.Should().BeGreaterThan(499);
    }

    [Fact]
    public void PoisonCountsAsAHit()
    {
        using var world = World();
        var (mob, a, _) = Hurt(world);
        mob.RegenTick(world.NextContext(0));
        Pass(world, mob, 9);

        mob.Damage(a, EDamageType.POISON, 2);
        Pass(world, mob, 9);

        mob.Health.Should().Be(498);
    }

    /// <summary>
    /// The earlier hitter dealt more (two rounds of 900, each followed by a whole recovery) than the one who kills it (1000, one round): if the list were only
    /// half forgotten, the first would own the drop. (The experience share is checked by the E2E: this world has no experience table.)
    /// </summary>
    [Fact]
    public void AtFullLife_TheListOfWhoHurtIt_IsForgotten_SoTheEarlierHitterGetsNothing()
    {
        using var world = World();
        var (mob, a, b) = Hurt(world, damage: 900);
        mob.RegenTick(world.NextContext(0));
        mob.DropOwner().Should().Be(a, "while it is hurt the one who hit it owns the drop");
        Pass(world, mob, 120);
        mob.Health.Should().Be(1000);
        mob.RegenTick(world.NextContext(1000)).Should().BeFalse("whole: off the list");
        mob.DropOwner().Should().BeNull("nobody hurt this one: it is whole");

        mob.Damage(a, EDamageType.NORMAL, 900); // a second round, and again whole
        mob.RegenTick(world.NextContext(0));
        Pass(world, mob, 120);
        mob.Health.Should().Be(1000);
        mob.RegenTick(world.NextContext(1000));

        mob.Damage(b, EDamageType.NORMAL, 1_000_000);

        mob.Dead.Should().BeTrue();
        mob.DropOwner().Should().Be(b, "only the second player's hits count");
    }

    /// <summary>The table forgets every line and the totals, the first eight too (<c>Release</c> only frees the pooled ones)</summary>
    [Fact]
    public void DamageTable_Clear_ForgetsTheInlineLinesAndTheTotals()
    {
        var table = new Pallasite.Game.DamageTable();
        for (uint i = 1; i <= 12; i++) table.Add(i, 0, 10 * i);

        table.Clear();

        (table.Count, table.Total, table.Remainder).Should().Be((0, 0L, 0L));
        table.Add(99, 0, 5);
        (table.Count, table[0].PlayerId, table[0].Damage).Should().Be((1, 99u, 5L));
    }

    [Fact]
    public void BeforeFullLife_TheListStays()
    {
        using var world = World();
        var (mob, a, _) = Hurt(world);
        mob.RegenTick(world.NextContext(0));

        Pass(world, mob, 20);

        mob.Health.Should().BeInRange(600, 700).And.BeLessThan(1000);
        mob.DropOwner().Should().Be(a);
    }

    [Fact]
    public void ADeadMonster_LeavesTheList()
    {
        using var world = World();
        var (mob, a, _) = Hurt(world);

        mob.Damage(a, EDamageType.NORMAL, 1_000_000);

        mob.RegenTick(world.NextContext(1000)).Should().BeFalse();
    }

    [Fact]
    public void WithoutRegenerationInItsData_NothingRecovers_AndItLeavesTheList()
    {
        using var world = World();
        var (mob, _, _) = Hurt(world);
        mob.Proto.RegenPercentage = 0;

        mob.RegenTick(world.NextContext(1000)).Should().BeFalse();
        Pass(world, mob, 100);

        mob.Health.Should().Be(500);
    }

    [Theory]
    [InlineData(false, 500)]
    [InlineData(true, 550)]
    public void AMetin_RecoversOnlyWhenTheOperatorAsks(bool stones, int expected)
    {
        using var world = World(stones: stones);
        var (mob, _, _) = Hurt(world);
        mob.Proto.Type = EEntityType.STONE;
        mob.RegenTick(world.NextContext(0));

        Pass(world, mob, 10);

        mob.Health.Should().Be(expected);
    }

    /// <summary>The map's part: the monster is on its list from the first hit and the tick reaches it until it is whole</summary>
    [Fact]
    public void TheMapLooksAtTheHurtOnes_AndTakesThemOffTheListWhenWhole()
    {
        using var world = World();
        var (mob, _, _) = Hurt(world, damage: 10);
        mob.HurtListed.Should().BeTrue();
        mob.Stop();
        mob.Proto.BattleType = EBattleType.MAGIC; // the monster does nothing here (no magic attack yet): no hit of its own to count

        world.Tick(0); // the map's first look starts the count
        world.Tick(10_000);
        world.Tick(1_000);

        mob.Health.Should().Be(1000, "recovered by the map's own tick");
        mob.HurtListed.Should().BeFalse();
    }
}
