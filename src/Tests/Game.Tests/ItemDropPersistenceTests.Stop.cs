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
}
