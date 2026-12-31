#pragma warning disable xUnit1051 // no waits
using AwesomeAssertions;
using Pallasite.Game;
using Xunit;

namespace Game.Tests;

/// <summary>The list a ranking is cut from: read once for everybody, a failed read kept a few seconds</summary>
public sealed class RankingTopTests
{
    private static readonly DateTime Start = new(2030, 1, 1, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public async Task AGoodRead_IsKeptThirtySeconds_AFailedOne_FiveAsync()
    {
        var top = new GameManagementModule.Top<int>();
        var reads = 0;
        Task<List<int>> GoodAsync() { reads++; return Task.FromResult(new List<int> { 1 }); }
        Task<List<int>> BadAsync() { reads++; return Task.FromException<List<int>>(new InvalidOperationException()); }

        await top.GetAsync(Start, GoodAsync);
        await top.GetAsync(Start.AddSeconds(29), GoodAsync);
        reads.Should().Be(1);
        await top.GetAsync(Start.AddSeconds(31), BadAsync).ContinueWith(_ => { }, TaskScheduler.Default);
        reads.Should().Be(2);

        // the database is down: the failure answers the requests of the next 5 seconds without a new read
        for (var i = 0; i < 3; i++) await top.GetAsync(Start.AddSeconds(32 + i), BadAsync).ContinueWith(_ => { }, TaskScheduler.Default);
        reads.Should().Be(2);
        await top.GetAsync(Start.AddSeconds(37), GoodAsync);
        reads.Should().Be(3);
    }
}
