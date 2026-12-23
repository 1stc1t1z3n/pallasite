using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Items;
using Pallasite.Game.Persistence;
using Pallasite.Tests;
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
        Queue.Time = TimeProvider.System; // the real clock: the database is really slow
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

    /// <summary>A slow database that fails nothing: the backlog behind the batch being written is late, and the queue says so between batches (and that it caught up)</summary>
    [Fact]
    public async Task ASlowDatabase_WithNoFailure_IsToldLateByTheNextChangeThatWaitsAsync()
    {
        Queue.Time = TimeProvider.System;
        Queue.LagLimit = TimeSpan.FromMilliseconds(150);
        var slow = true;
        _writeFailures.When(_ =>
        {
            if (slow) Thread.Sleep(100); // each command takes its time, none fails
            return false;
        });
        var told = false;
        using (MoveScope.Begin(MoveReason.GmCommand))
        {
            Queue.SaveItem(new ItemInstance { ItemId = VNUM, Count = 1, PlayerId = PLAYER_ID }, null); // the batch the slow database is busy with
            await Task.Delay(30, TestContext.Current.CancellationToken);
            for (var i = 0; i < 7; i++) Queue.SaveItem(new ItemInstance { ItemId = VNUM, Count = 1, PlayerId = PLAYER_ID }, null); // the backlog behind it
        }

        for (var i = 0; i < 300 && !told && Queue.Pending > 0; i++)
        {
            told = Queue.Lagging;
            await Task.Delay(10, TestContext.Current.CancellationToken);
        }

        slow = false;
        await Queue.FlushAsync();
        told.Should().BeTrue("the changes behind the batch in the database waited past the limit, and nothing had failed");
        Queue.Lagging.Should().BeFalse("it caught up");
    }

    /// <summary>The database is down for ten minutes while the game goes on queueing: the age keeps growing past what the ring holds</summary>
    [Fact]
    public async Task TheOldestWait_KeepsGrowing_BeyondTheSamplesOfTheRingAsync()
    {
        var time = new Microsoft.Extensions.Time.Testing.FakeTimeProvider();
        Queue.Time = time;
        _writeFailures.When(_ => true);
        for (var second = 0; second < 600; second++) // far more samples than the ring holds, changes coming all the while
        {
            using (MoveScope.Begin(MoveReason.GmCommand)) Queue.SaveItem(new ItemInstance { ItemId = VNUM, Count = 1, PlayerId = PLAYER_ID }, null);
            time.Advance(TimeSpan.FromSeconds(1));
        }

        Queue.OldestWait.Should().BeGreaterThan(TimeSpan.FromSeconds(590), "ten minutes of waiting, not the two minutes the ring holds");
        var before = Queue.OldestWait;
        time.Advance(TimeSpan.FromSeconds(60));
        Queue.OldestWait.Should().BeGreaterThan(before + TimeSpan.FromSeconds(55), "it keeps growing while the queue is stuck");

        await StopFailingAsync();
        await Queue.FlushAsync();
        Queue.OldestWait.Should().Be(TimeSpan.Zero, "it drops when the queue catches up");
    }

    /// <summary>The counter of samples passes the limit of an int: the queue keeps taking samples on the tick and the age stays right</summary>
    [Fact]
    public async Task TheSamples_KeepWorking_WhenTheCounterPassesTheLimitOfAnIntAsync()
    {
        var time = new Microsoft.Extensions.Time.Testing.FakeTimeProvider();
        Queue.Time = time;
        Queue.SamplesWritten = int.MaxValue - 5;
        _writeFailures.When(_ => true);
        for (var second = 0; second < 40; second++)
        {
            using (MoveScope.Begin(MoveReason.GmCommand)) Queue.SaveItem(new ItemInstance { ItemId = VNUM, Count = 1, PlayerId = PLAYER_ID }, null);
            time.Advance(TimeSpan.FromSeconds(1));
        }

        Queue.OldestWait.Should().BeGreaterThan(TimeSpan.FromSeconds(35));
        await StopFailingAsync();
        await Queue.FlushAsync();
    }
}
