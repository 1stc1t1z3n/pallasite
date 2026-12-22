using AwesomeAssertions;
using Microsoft.Extensions.Time.Testing;
using Pallasite.API.Game.Types;
using Pallasite.Game.Channels;

namespace Game.Tests;

/// <summary>C1b: the state a channel tells (by the real numbers), who comes in when it is full, and the places kept for who lost the connection</summary>
public sealed class ChannelStateTests
{
    private static ChannelState State(int max, int busy, int reserved, FakeTimeProvider? time = null) =>
        new(new ChannelInfo(1, "CH1", max, busy, reservedSeconds: reserved), time);

    [Fact]
    public void TheStateFollowsTheNumbers_NormalBusyFull()
    {
        var state = State(10, 70, 0);

        state.Status.Should().Be(EServerStatus.ONLINE);
        for (var i = 0; i < 6; i++) state.Add();
        state.Status.Should().Be(EServerStatus.ONLINE, "6 of 10 is below 70 %");
        state.Add();
        state.Status.Should().Be(EServerStatus.ONLINE_BUSY, "7 of 10 is 70 %");
        state.HasRoom.Should().BeTrue();
        for (var i = 0; i < 3; i++) state.Add();
        (state.Status, state.HasRoom, state.Count).Should().Be((EServerStatus.ONLINE_FULL, false, 10));
        state.Remove(null, handedOver: false);
        state.Status.Should().Be(EServerStatus.ONLINE_BUSY);
        state.HasRoom.Should().BeTrue();
    }

    [Fact]
    public void WhoLostTheConnection_KeepsAPlaceForTheTime_AndWhoWasHandedOverDoesNot()
    {
        var time = new FakeTimeProvider();
        var state = State(1, 70, 120, time);
        var lost = Guid.NewGuid();
        var warped = Guid.NewGuid();
        state.Add();
        state.Add();
        state.Remove(lost, handedOver: false);
        state.Remove(warped, handedOver: true);

        state.KeepsAPlace(lost).Should().BeTrue();
        state.KeepsAPlace(warped).Should().BeFalse("it went to another core: it is not coming back to wait at this door");
        state.KeepsAPlace(Guid.NewGuid()).Should().BeFalse();
        time.Advance(TimeSpan.FromSeconds(119));
        state.KeepsAPlace(lost).Should().BeTrue();
        time.Advance(TimeSpan.FromSeconds(2));
        state.KeepsAPlace(lost).Should().BeFalse("the time is over");
    }

    [Fact]
    public void WithNoReservedTime_NobodyKeepsAPlace()
    {
        var state = State(1, 70, 0);
        var lost = Guid.NewGuid();
        state.Add();

        state.Remove(lost, handedOver: false);

        state.KeepsAPlace(lost).Should().BeFalse();
    }

    [Fact]
    public async Task TheLastPlace_IsTakenInOneStep_WhenManyLogInAtTheSameMomentAsync()
    {
        var state = State(5, 70, 0);
        var seats = await Task.WhenAll(Enumerable.Range(0, 200).Select(_ => Task.Run(() => state.Take(exempt: false), TestContext.Current.CancellationToken)));

        seats.Count(s => s is not null).Should().Be(5);
        state.Count.Should().Be(5);
        state.Take(exempt: true).Should().NotBeNull("who is exempt passes a full channel");
        state.Count.Should().Be(6);
    }

    [Fact]
    public void ASeat_GoesBackWhenItIsDisposed_UnlessTheConnectionKeptIt()
    {
        var state = State(2, 70, 0);
        using (state.Take(exempt: false)) state.Count.Should().Be(1);
        state.Count.Should().Be(0, "the login ended before the connection counted");

        var kept = state.Take(exempt: false)!;
        kept.Keep();
        kept.Dispose();
        state.Count.Should().Be(1, "the connection counts and gives it back at its end");
    }

    [Fact]
    public void WhoLeavesOnPurpose_KeepsNoPlace()
    {
        var state = State(1, 70, 120);
        var quit = Guid.NewGuid();
        state.Add();
        state.Remove(quit, handedOver: false, onPurpose: true);

        state.KeepsAPlace(quit).Should().BeFalse();
    }
}
