using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Pallasite.API;
using Pallasite.API.Extensions;
using Pallasite.API.Game.Types.Monsters;
using Pallasite.API.Game.World;
using Pallasite.Game.Extensions;
using Pallasite.Game.Persistence;
using Pallasite.Game.PlayerUtils;

namespace Pallasite.Game.Market;

/// <summary>
/// Moves the listings whose time is over to the box of their sellers, every minute and in small batches. One conditional update per row, so
/// two processes running it, or the same minute twice, change nothing more. It never touches the tick: the seller is told with a text if
/// this process has him (the other characters learn it from the box).
/// </summary>
internal sealed class MarketEndJob(IServiceScopeFactory scopes, IOptions<GameOptions> options, IWorld world, IItemManager items,
    TimeProvider time, ILogger<MarketEndJob> logger, SimulationThread? simulation = null, Quest.QuestBinding? binding = null) : BackgroundService
{
    internal const int Batch = 50;
    private bool _boundDone;

    internal static readonly TimeSpan Every = TimeSpan.FromMinutes(1);

    /// <summary>
    /// With the market on, the check of a seller under a ban needs the sanctions service: it is taken from the scope of each purchase, and
    /// without it the check would silently not exist, so the start fails instead.
    /// </summary>
    public override Task StartAsync(CancellationToken cancellationToken)
    {
        if (options.Value.Market.Enabled)
        {
            using var scope = scopes.CreateScope();
            if (scope.ServiceProvider.GetService<ISanctionService>() is null)
            {
                throw new InvalidOperationException("Game:Market:Enabled needs an ISanctionService (the check of sellers under a sanction); none is registered");
            }

            if (scope.ServiceProvider.GetService<ICommandManager>() is null)
            {
                logger.LogWarning("The market is on but there is no command manager: the warnings of the market reach nobody (only the log)");
            }
        }

        return base.StartAsync(cancellationToken);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Every, time);
        while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
        {
            if (!options.Value.Market.Enabled) continue;
            try
            {
                await RunOnceAsync(stoppingToken);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                logger.LogWarning(e, "The market's end of time job failed; it runs again in a minute");
            }
        }
    }

    /// <summary>The world and the connections belong to the tick (ADR-001): the texts are posted to it, not sent from here</summary>
    private void OnTheTick(Action work)
    {
        if (simulation is { IsRunning: true, IsCurrent: false }) simulation.Posted.Enqueue(work);
        else work();
    }

    private void Tell(IReadOnlyList<MarketEnded> ended)
    {
        foreach (var row in ended)
        {
            if (world.GetPlayerByPid(row.PlayerId) is { } player)
            {
                player.SendText(Texts.Market.Ended, items.GetItem(row.Vnum)?.TranslatedName ?? "?");
            }
        }
    }

    /// <summary>One pass: up to a few batches, so a long backlog does not hold the database</summary>
    internal async Task<int> RunOnceAsync(CancellationToken token)
    {
        var total = 0;
        // what the server bound to its owners (a quest's drops) cannot lie on the market: it ends now, and goes back to the box of its seller as any end
        if (!_boundDone && (binding?.Done ?? true)) // not before the quests bound their items: a slow start would miss the look for good
        {
            await using var bound = scopes.CreateAsyncScope();
            var repo = bound.ServiceProvider.GetRequiredService<IMarketRepository>();
            var refused = (await repo.OpenVnumsAsync()).Where(v => items.GetItem(v) is { } p && (p.AntiFlags & WayOut.Market) != 0).ToArray();
            if (refused.Length > 0) await repo.EndNowAsync(refused);
            _boundDone = true; // the flags are set at the start and not again: one look is enough, but only once it was made (a run that threw looks again)
        }

        for (var i = 0; i < 5 && !token.IsCancellationRequested; i++)
        {
            await using var scope = scopes.CreateAsyncScope();
            var ended = await scope.ServiceProvider.GetRequiredService<IMarketRepository>().EndExpiredAsync(Batch);
            if (ended.Count > 0) OnTheTick(() => Tell(ended));

            total += ended.Count;
            if (ended.Count < Batch) break;
        }

        var sales = options.Value.Market.SalesKeptDays;
        if (sales > 0)
        {
            await using var old = scopes.CreateAsyncScope();
            await old.ServiceProvider.GetRequiredService<IMarketRepository>().DeleteOldSalesAsync(time.GetUtcNow().UtcDateTime.AddDays(-sales), Batch);
        }

        // yang taken for a collection that was never sealed goes back to the balance, once
        await using var takes = scopes.CreateAsyncScope();
        total += await takes.ServiceProvider.GetRequiredService<IMarketRepository>().ReturnExpiredTakesAsync(Batch);

        return total;
    }
}
