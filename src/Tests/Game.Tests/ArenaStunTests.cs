using AwesomeAssertions;
using Pallasite.Game.Matches;
using Pallasite.Game.World.Entities;
using Pallasite.Tests;
using Xunit;

namespace Game.Tests;

/// <summary>In an arena match a second stun within 10 s lasts half as long and a third does nothing; outside a match nothing changes</summary>
public sealed class ArenaStunTests
{
    private static readonly TimeSpan Stun = TimeSpan.FromSeconds(8);

    private static (TickWorld World, PlayerEntity Player) Fighter(bool inMatch)
    {
        var world = new TickWorld(mobs: 0, players: 1, firstPlayerId: 1000);
        var player = world.Players[0];
        if (inMatch)
            world.Get<MatchRegistry>().Add(new Match(1, [player.Player.Id], [999]) { State = MatchState.Round }).Should().BeTrue();
        return (world, player);
    }

    /// <summary>One stun, then the stun is taken off (so the next one is not "a longer one already on"); what it lasted</summary>
    private static TimeSpan StunOnce(PlayerEntity player)
    {
        player.RemoveBadStatus();
        player.StartStun(Stun);
        return player.StunLeft;
    }

    [Fact]
    public void FirstStunWhole_SecondHalf_ThirdNothing()
    {
        var (world, player) = Fighter(inMatch: true);
        using var _ = world;

        StunOnce(player).Should().Be(Stun);
        StunOnce(player).Should().Be(Stun / 2);
        StunOnce(player).Should().Be(TimeSpan.Zero);
        player.IsStunned.Should().BeFalse("the third does nothing");
        StunOnce(player).Should().Be(TimeSpan.Zero, "and so does the fourth, inside the same ten seconds");
    }

    [Fact]
    public void After10SecondsFromTheFirst_TheNextStunIsAFirstOneAgain_AndARefusedStunDoesNotMoveTheWindow()
    {
        var (world, player) = Fighter(inMatch: true);
        using var _ = world;

        StunOnce(player).Should().Be(Stun);
        world.Tick(5_000);
        StunOnce(player).Should().Be(Stun / 2);
        world.Tick(4_000);
        StunOnce(player).Should().Be(TimeSpan.Zero, "9 s from the first");
        world.Tick(1_500); // 10.5 s from the first; the refused one at 9 s did not start a window
        StunOnce(player).Should().Be(Stun, "a first one again");
    }

    [Fact]
    public void ANewRound_StartsTheCountAnew()
    {
        var (world, player) = Fighter(inMatch: true);
        using var _ = world;
        StunOnce(player);
        StunOnce(player);

        player.StandForRound(player.PositionX, player.PositionY);

        StunOnce(player).Should().Be(Stun);
    }

    [Fact]
    public void OutsideAMatch_EveryStunIsWhole()
    {
        var (world, player) = Fighter(inMatch: false);
        using var _ = world;

        for (var i = 0; i < 4; i++) StunOnce(player).Should().Be(Stun);
    }

    [Fact]
    public void ASecondStunCutBelowWhatIsStillOn_DoesNothing_AndIsNotCounted()
    {
        var (world, player) = Fighter(inMatch: true);
        using var _ = world;

        player.StartStun(TimeSpan.FromSeconds(5));
        world.Tick(1_000);
        player.StartStun(TimeSpan.FromSeconds(5)); // half is 2.5 s, below the 4 s left: nothing begins
        player.StunLeft.Should().BeCloseTo(TimeSpan.FromSeconds(4), TimeSpan.FromMilliseconds(100));
        world.Tick(5_000); // the first has ended, 6 s from its start

        StunOnce(player).Should().Be(Stun / 2, "that one is the second, half: the one that did nothing was not counted");
        StunOnce(player).Should().Be(TimeSpan.Zero, "and the next is the third");
    }
}
