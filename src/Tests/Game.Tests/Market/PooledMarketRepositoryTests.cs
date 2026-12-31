using System.Collections.Concurrent;
using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Pallasite.Game.Market;
using Pallasite.Game.Persistence;
using Pallasite.Tests;
using Xunit;

namespace Game.Tests;

/// <summary>The market's database calls run on the pool and never on the thread that asks (the tick); what they answer and throw comes back to the caller</summary>
public sealed class PooledMarketRepositoryTests
{
    [Fact]
    public async Task EveryCall_RunsOffTheCallersThread_AndItsAnswerAndItsErrorComeBack()
    {
        var ranOn = new ConcurrentQueue<int>();
        var inner = Substitute.For<IMarketRepository>();
        inner.NowAsync().Returns(_ =>
        {
            ranOn.Enqueue(Environment.CurrentManagedThreadId);
            return Task.FromResult(new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc));
        });
        inner.BalanceAsync(Arg.Any<Guid>()).Returns(_ =>
        {
            ranOn.Enqueue(Environment.CurrentManagedThreadId);
            return Task.FromException<long>(new InvalidOperationException("the database said no"));
        });
        var pooled = new PooledMarketRepository(inner);
        var caller = 0;
        Task<DateTime>? now = null;
        Task<long>? balance = null;
        using var asked = new ManualResetEventSlim();
        using var over = new ManualResetEventSlim();
        // a thread of its own that stays held until the end, as the tick is: the pool cannot take it back after an await
        var thread = new Thread(() =>
        {
            caller = Environment.CurrentManagedThreadId;
            now = pooled.NowAsync();
            balance = pooled.BalanceAsync(Guid.NewGuid());
            asked.Set();
            over.Wait(TimeSpan.FromSeconds(30));
        }) { IsBackground = true };
        thread.Start();
        asked.Wait(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

#pragma warning disable VSTHRD003 // the tasks were started by the held thread on purpose
        (await now!).Should().Be(new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc));
        await FluentActions.Awaiting(() => balance!).Should().ThrowAsync<InvalidOperationException>().WithMessage("the database said no");
#pragma warning restore VSTHRD003
        over.Set();
        thread.Join();

        ranOn.Should().HaveCount(2).And.NotContain(caller);
    }

    [Fact]
    public void TheGameServer_GivesTheMarketTheRepositoryOnThePool()
    {
        using var world = new TickWorld(0, 1);
        using var scope = world.Get<IServiceScopeFactory>().CreateScope();

        scope.ServiceProvider.GetRequiredService<IMarketRepository>().Should().BeOfType<PooledMarketRepository>();
    }
}
