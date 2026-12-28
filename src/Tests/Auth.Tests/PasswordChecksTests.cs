using AwesomeAssertions;
using Pallasite.Auth;
using Xunit;

namespace Auth.Tests;

/// <summary>The turns of the password checks, with checks that wait until the test lets them go (a slow hasher)</summary>
public sealed class PasswordChecksTests : IDisposable
{
    private static readonly TimeSpan Soon = TimeSpan.FromSeconds(10);
    private readonly ManualResetEventSlim _go = new();
    private readonly SemaphoreSlim _started = new(0);
    private PasswordChecks? _checks;
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>A queue for <paramref name="places"/> waiting, at <paramref name="atOnce"/> at a time</summary>
    private PasswordChecks Checks(int atOnce, int places, int perAddress = 0) =>
        _checks = new PasswordChecks(atOnce, perAddress, TimeSpan.FromSeconds((double)places / atOnce), 1);

    private Task<PasswordTurn> SlowAsync(PasswordChecks checks, string? address = null, Func<bool>? gone = null) =>
        checks.RunAsync(() =>
        {
            _started.Release();
            _go.Wait(Soon, Ct);
        }, address, gone);

    private async Task StartedAsync(int count)
    {
        for (var i = 0; i < count; i++) (await _started.WaitAsync(Soon, Ct)).Should().BeTrue();
    }

    [Fact]
    public async Task TheCheckAfterTheLastThatRuns_WaitsForItsTurnAsync()
    {
        var checks = Checks(atOnce: 2, places: 4);
        var running = new[] { SlowAsync(checks), SlowAsync(checks) };
        await StartedAsync(2);

        var third = SlowAsync(checks);

        (await _started.WaitAsync(TimeSpan.FromMilliseconds(200), Ct)).Should().BeFalse("two run, the third waits");
        third.IsCompleted.Should().BeFalse();
        _go.Set();
        (await Task.WhenAll([.. running, third]).WaitAsync(Soon, Ct)).Should().AllBeEquivalentTo(PasswordTurn.Done);
    }

    [Fact]
    public async Task PastTheQueue_TheAnswerIsFullAtOnceAsync()
    {
        var checks = Checks(atOnce: 1, places: 2);
        _ = SlowAsync(checks);
        await StartedAsync(1);
        _ = SlowAsync(checks);
        _ = SlowAsync(checks);

        var beyond = SlowAsync(checks);

        beyond.IsCompletedSuccessfully.Should().BeTrue("it does not wait");
        (await beyond).Should().Be(PasswordTurn.Full);
        _go.Set();
    }

    [Fact]
    public async Task AnAddressHoldsNoMoreThanItsPlaces_AndTheOthersStillGetInAsync()
    {
        var checks = Checks(atOnce: 1, places: 10, perAddress: 2);
        _ = SlowAsync(checks);
        await StartedAsync(1);
        _ = SlowAsync(checks, "a");
        _ = SlowAsync(checks, "a");

        (await SlowAsync(checks, "a").WaitAsync(Soon, Ct)).Should().Be(PasswordTurn.Full);
        var other = SlowAsync(checks, "b");

        _go.Set();
        (await other.WaitAsync(Soon, Ct)).Should().Be(PasswordTurn.Done);
    }

    [Fact]
    public async Task WhoLeft_FreesItsPlace_AndIsNotCheckedAsync()
    {
        var checks = Checks(atOnce: 1, places: 1);
        _ = SlowAsync(checks);
        await StartedAsync(1);
        var left = false;
        var leaver = SlowAsync(checks, gone: () => Volatile.Read(ref left));
        (await SlowAsync(checks).WaitAsync(Soon, Ct)).Should().Be(PasswordTurn.Full);

        Volatile.Write(ref left, true);
        var next = SlowAsync(checks);

        (await leaver.WaitAsync(Soon, Ct)).Should().Be(PasswordTurn.Gone);
        _go.Set();
        (await next.WaitAsync(Soon, Ct)).Should().Be(PasswordTurn.Done);
        _started.CurrentCount.Should().Be(1, "only the next one ran after the first");
    }

    [Fact]
    public async Task TheTurnsAreInTheOrderOfArrivalAsync()
    {
        var checks = Checks(atOnce: 1, places: 10);
        _ = SlowAsync(checks);
        await StartedAsync(1);
        var order = new List<int>();
        var turns = Enumerable.Range(0, 5).Select(i => checks.RunAsync(() => order.Add(i))).ToArray();

        _go.Set();
        await Task.WhenAll(turns).WaitAsync(Soon, Ct);

        order.Should().Equal(0, 1, 2, 3, 4);
    }

    [Fact]
    public async Task OneCheckThatRanLong_DoesNotShortenTheQueueAsync()
    {
        var checks = _checks = new PasswordChecks(1, 0, TimeSpan.FromSeconds(1), 0.5); // two places
        await checks.RunAsync(() => Thread.Sleep(1200)).WaitAsync(Soon, Ct);
        _ = SlowAsync(checks);
        await StartedAsync(1);

        var waiting = new[] { SlowAsync(checks), SlowAsync(checks) };

        waiting.Should().NotContain(x => x.IsCompleted, "both got a place");
        _go.Set();
        (await Task.WhenAll(waiting).WaitAsync(Soon, Ct)).Should().AllBeEquivalentTo(PasswordTurn.Done);
    }

    [Fact]
    public async Task ACheckThatThrows_ThrowsToWhoAsked_AndTheNextRunsAsync()
    {
        var checks = Checks(atOnce: 1, places: 2);

        var bad = () => checks.RunAsync(() => throw new ArgumentException("not a hash")).WaitAsync(Soon, Ct);

        await bad.Should().ThrowAsync<ArgumentException>();
        (await checks.RunAsync(() => { }).WaitAsync(Soon, Ct)).Should().Be(PasswordTurn.Done);
    }

    public void Dispose()
    {
        _go.Set();
        _checks?.Dispose();
        _go.Dispose();
        _started.Dispose();
    }
}
