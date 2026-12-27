using AwesomeAssertions;
using Microsoft.Extensions.Time.Testing;
using Pallasite;
using Pallasite.Core.Networking;
using Xunit;

namespace Core.Tests;

public class FaultLimitTests
{
    private readonly FakeTimeProvider _time = new();

    private PacketRateLimiter Limiter(int limit, int seconds = 10) =>
        new(new PacketLimitOptions { FaultsPerWindow = limit, FaultWindowSeconds = seconds }, _time);

    [Fact]
    public void TheFirstFaultOverTheLimit_IsTheOnlyOneThatSaysSo()
    {
        var limiter = Limiter(3);

        Enumerable.Range(0, 6).Select(_ => limiter.Fault()).ToList().Should().Equal(false, false, false, true, false, false);
    }

    [Fact]
    public void FaultsOfAWindowThatEnded_DoNotCount()
    {
        var limiter = Limiter(3);
        for (var i = 0; i < 3; i++) limiter.Fault();

        _time.Advance(TimeSpan.FromSeconds(10));

        Enumerable.Range(0, 3).Select(_ => limiter.Fault()).ToList().Should().AllBeEquivalentTo(false);
        limiter.Fault().Should().BeTrue();
    }

    [Theory]
    [InlineData(0, 10)]
    [InlineData(3, 0)]
    public void Zero_IsNoLimit(int limit, int seconds)
    {
        var limiter = Limiter(limit, seconds);

        Enumerable.Range(0, 1000).Select(_ => limiter.Fault()).ToList().Should().AllBeEquivalentTo(false);
    }

    [Fact]
    public void FaultsFromTwoThreads_AreAllCounted()
    {
        var limiter = Limiter(100_000);
        var over = 0;

        Parallel.For(0, 100_001, _ =>
        {
            if (limiter.Fault()) Interlocked.Increment(ref over);
        });

        over.Should().Be(1);
    }
}
