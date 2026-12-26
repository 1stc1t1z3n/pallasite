using AwesomeAssertions;
using Pallasite.Game.Matches;
using Pallasite.Game.World.Entities;
using Pallasite.Tests;
using Xunit;

namespace Game.Tests;

/// <summary>In an arena match the first slow lasts 4 s at most, the second half of that and the third nothing, in 10 s; outside a match nothing changes</summary>
public sealed class ArenaSlowTests
{
    private static (TickWorld World, PlayerEntity Player) Fighter(bool inMatch)
    {
        var world = new TickWorld(mobs: 0, players: 1, firstPlayerId: 1000);
        var player = world.Players[0];
        if (inMatch)
            world.Get<MatchRegistry>().Add(new Match(1, [player.Player.Id], [999]) { State = MatchState.Round }).Should().BeTrue();
        return (world, player);
    }

    private static TimeSpan SlowOnce(PlayerEntity player, int seconds)
    {
        player.RemoveBadStatus();
        player.StartSlow(TimeSpan.FromSeconds(seconds), 30);
        return player.SlowLeft;
    }

    [Theory]
    [InlineData(20, 4, 2)] // a long slow is cut to 4 and then halved
    [InlineData(4, 4, 2)]
    [InlineData(3, 3, 1.5)] // a shorter one keeps its length, and the second is half of it
    public void FirstSlowAtMost4Seconds_SecondHalf_ThirdNothing(int seconds, double first, double second)
    {
        var (world, player) = Fighter(inMatch: true);
        using var _ = world;

        SlowOnce(player, seconds).Should().Be(TimeSpan.FromSeconds(first));
        SlowOnce(player, seconds).Should().Be(TimeSpan.FromSeconds(second));
        SlowOnce(player, seconds).Should().Be(TimeSpan.Zero);
        player.IsSlowed.Should().BeFalse("the third does nothing");
    }

    [Fact]
    public void After10SecondsFromTheFirst_TheNextSlowIsAFirstOneAgain()
    {
        var (world, player) = Fighter(inMatch: true);
        using var _ = world;

        SlowOnce(player, 20);
        world.Tick(5_000);
        SlowOnce(player, 20).Should().Be(TimeSpan.FromSeconds(2));
        world.Tick(5_500);
        SlowOnce(player, 20).Should().Be(TimeSpan.FromSeconds(4), "10.5 s from the first");
    }

    [Fact]
    public void LeavingAMatch_ClearsTheCountOfTheSlows()
    {
        var (world, player) = Fighter(inMatch: true);
        using var _ = world;
        SlowOnce(player, 20);
        SlowOnce(player, 20).Should().Be(TimeSpan.FromSeconds(2));

        player.LeaveMatch();

        player.SlowCountInWindow.Should().Be(0);
    }

    [Fact]
    public void OutsideAMatch_EverySlowIsWhole()
    {
        var (world, player) = Fighter(inMatch: false);
        using var _ = world;

        for (var i = 0; i < 4; i++) SlowOnce(player, 20).Should().Be(TimeSpan.FromSeconds(20));
    }

    [Fact]
    public void ANewRound_StartsTheCountAnew()
    {
        var (world, player) = Fighter(inMatch: true);
        using var _ = world;
        SlowOnce(player, 20);
        SlowOnce(player, 20);

        player.StandForRound(player.PositionX, player.PositionY);

        SlowOnce(player, 20).Should().Be(TimeSpan.FromSeconds(4));
    }
}
