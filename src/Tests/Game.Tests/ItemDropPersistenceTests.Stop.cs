using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Game.Tests;

public sealed partial class ItemDropPersistenceTests
{
    /// <summary>The queue stops last: another service used up the host's time and the token arrives cancelled, every save still lands</summary>
    [Fact]
    public async Task Stop_WithTheHostsTokenAlreadyCancelled_StillWritesEverythingAsync()
    {
        Queue.AggregateWindow = TimeSpan.FromHours(1);
        for (var i = 0; i < 20; i++) await GiveStackAsync(1);

        await Queue.StopAsync(new CancellationToken(canceled: true));

        Queue.Pending.Should().Be(0);
        (await _db.Items.AsNoTracking().CountAsync(x => x.ItemId == VNUM, TestContext.Current.CancellationToken))
            .Should().Be(20, "the drain has its own time");
    }

    /// <summary>The database does not answer: the stop ends at its own limit, whatever the host's token says</summary>
    [Fact]
    public async Task Stop_WithTheDatabaseDown_EndsWithinTheLimitAsync()
    {
        Queue.StopLimit = TimeSpan.FromSeconds(1);
        _writeFailures.When(_ => true); // nothing is answered, not even SELECT 1
        var giving = Task.Run(() => GiveStackAsync(1), TestContext.Current.CancellationToken); // waits for a commit that never comes
        await Task.Delay(300, TestContext.Current.CancellationToken);
        var clock = System.Diagnostics.Stopwatch.StartNew();

        await Queue.StopAsync(CancellationToken.None);

        clock.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(5));
        Queue.NotWritten.Should().BeGreaterThan(0, "what was not written is told, not hidden");
#pragma warning disable VSTHRD003 // started above on purpose: it must be waiting when the queue stops
        await Assert.ThrowsAnyAsync<Exception>(() => giving);
#pragma warning restore VSTHRD003 // the caller is told it was not written
        await StopFailingAsync();
        (await _db.Items.AsNoTracking().CountAsync(x => x.ItemId == VNUM, TestContext.Current.CancellationToken)).Should().Be(0);
    }

    /// <summary>Nothing waits: no age. The database does not answer: the oldest change gets older, the queue says it is late once, and it says it caught up when the writes land</summary>
    [Fact]
    public async Task TheOldestWait_GrowsWhileTheDatabaseIsDown_AndTheLagIsToldOnceAsync()
    {
        Queue.OldestWait.Should().Be(TimeSpan.Zero);
        Queue.LagLimit = TimeSpan.FromMilliseconds(200);
        Queue.RetryBaseDelay = TimeSpan.FromMilliseconds(100);
        _writeFailures.When(_ => true);
        var giving = Task.Run(() => GiveStackAsync(1), TestContext.Current.CancellationToken);

        await Task.Delay(1000, TestContext.Current.CancellationToken);

        Queue.Pending.Should().BeGreaterThan(0);
        Queue.OldestWait.Should().BeGreaterThan(TimeSpan.FromMilliseconds(500));
        Queue.Lagging.Should().BeTrue("it passed the limit and said so");

        await StopFailingAsync();
#pragma warning disable VSTHRD003 // started above on purpose
        await giving.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
#pragma warning restore VSTHRD003
        await Queue.FlushAsync();
        Queue.Pending.Should().Be(0);
        Queue.OldestWait.Should().Be(TimeSpan.Zero);
        Queue.Lagging.Should().BeFalse("it caught up");
    }
}
