using AwesomeAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Pallasite.Game.Features;

namespace Game.Tests;

/// <summary>A server that stops waits for the writes of the scores that are on their way</summary>
public class ScoreWritesTests
{
    [Fact]
    public async Task TheStop_WaitsForAWriteOnItsWay_AndForgetsTheOnesThatEndedAsync()
    {
        var writes = new ScoreWrites(NullLogger<ScoreWrites>.Instance);
        var gate = new TaskCompletionSource<bool>();
        var done = Task.FromResult(true);
        _ = writes.TrackAsync(done);
        var slow = writes.TrackAsync(gate.Task);

        var stop = writes.StopAsync(CancellationToken.None);
        await Task.Delay(100, TestContext.Current.CancellationToken);
        stop.IsCompleted.Should().BeFalse("a write is still on its way");

        gate.SetResult(true);
        await stop.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        (await slow).Should().BeTrue();
        await TestServerWait.UntilAsync(() => writes.Open == 0);
    }

    [Fact]
    public async Task AWriteThatFails_DoesNotMakeTheStopFailAsync()
    {
        var writes = new ScoreWrites(NullLogger<ScoreWrites>.Instance);
        _ = writes.TrackAsync(Task.FromException<bool>(new InvalidOperationException("boom")));
        await writes.Invoking(w => w.StopAsync(CancellationToken.None)).Should().NotThrowAsync();
    }
}

internal static class TestServerWait
{
    public static async Task UntilAsync(Func<bool> condition)
    {
        for (var i = 0; i < 100 && !condition(); i++) await Task.Delay(20);
        condition().Should().BeTrue();
    }
}
