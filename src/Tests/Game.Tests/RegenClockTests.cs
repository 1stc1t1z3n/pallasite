using AwesomeAssertions;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Game.Types.Entities;
using Pallasite.Tests;

namespace Game.Tests;

/// <summary>The clock of the regeneration of life and of spirit (every 3 s) begins when the bar drops below the maximum, not before</summary>
public class RegenClockTests
{
    /// <summary>A player with a big maximum of life and spirit, so that a loss of 100 is far from it (the world's players have small ones)</summary>
    private static Pallasite.Game.World.Entities.PlayerEntity Big(TickWorld world)
    {
        var player = world.Players[0];
        player.AddAffect(300, EApplyType.MAX_HP, 1_000_000, 0, 0, 0);
        player.AddAffect(301, EApplyType.MAX_SP, 1_000_000, 0, 0, 0);
        return player;
    }

    private static void Seconds(TickWorld world, double seconds)
    {
        for (var i = 0; i < seconds * 10; i++) world.ServerTick(100);
    }

    [Fact]
    public void TheFirstLossAfterARest_IsNotGivenBackAtOnce_ForLifeAndSpirit()
    {
        using var world = new TickWorld(mobs: 0, players: 1, firstPlayerId: 1000);
        var player = Big(world);
        var (maxHp, maxSp) = (player.GetPoint(EPoint.MAX_HP), player.GetPoint(EPoint.MAX_SP));
        (player.Health, player.Mana) = (maxHp - 100, maxSp - 100);
        Seconds(world, 5); // the first loss is given back, and the bars are full
        (player.Health, player.Mana).Should().Be((maxHp, maxSp));
        Seconds(world, 20); // a long rest with both bars full: the clock must not run meanwhile

        var (hp, sp) = (player.Health - 100, player.Mana - 100);
        (player.Health, player.Mana) = (hp, sp);
        Seconds(world, 2);

        player.Health.Should().Be(hp, "the 3 seconds of the life begin at the loss");
        player.Mana.Should().Be(sp, "and those of the spirit");
        Seconds(world, 1.5);
        player.Health.Should().BeGreaterThan(hp);
        player.Mana.Should().BeGreaterThan(sp);
    }

    [Fact]
    public void ABarThatStaysBelowTheMaximum_GivesBackEvery3Seconds_AsBefore()
    {
        using var world = new TickWorld(mobs: 0, players: 1, firstPlayerId: 1000);
        var player = Big(world);
        (player.Health, player.Mana) = (1, 1);
        Seconds(world, 4);
        var first = player.Health;
        first.Should().BeGreaterThan(1);

        Seconds(world, 4);

        player.Health.Should().BeGreaterThan(first, "the clock goes on while the bar is not full");
    }
}
