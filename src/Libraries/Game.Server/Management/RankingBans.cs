using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Pallasite.API;

namespace Pallasite.Game.Management;

/// <summary>A ranking was asked before the sanctions service answered once: showing it could list banned characters</summary>
internal sealed class RankingNotReadyException(Exception inner) : InvalidOperationException("The ranking is not ready: the bans are not known yet", inner);

/// <summary>Who a public ranking leaves out</summary>
internal static class RankingBans
{
    /// <summary>The longest a ranking waits for the auth database</summary>
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(2);

    /// <summary>
    /// Of these accounts, the banned ones. The sanctions belong to the auth server, so they are asked for apart, once per read of a ranking. Without
    /// an answer the ranking goes out all the same, with the ones known from the last time: the log says so. Before the first answer there
    /// is nothing known (<paramref name="last"/> null): a ranking then would show banned characters, so it is not ready
    /// (<see cref="RankingNotReadyException"/>).
    /// </summary>
    public static async Task<HashSet<Guid>> AmongAsync(IServiceProvider services, string ranking, IEnumerable<Guid> accounts, HashSet<Guid>? last,
        ILogger? logger, CancellationToken token)
    {
        try
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
            limit.CancelAfter(Limit);
            var banned = (await services.GetRequiredService<ISanctionService>().BannedAmongAsync([.. accounts.Distinct()], limit.Token).WaitAsync(limit.Token)).ToHashSet();
            logger?.LogDebug("Ranking {Ranking}: the {Count} banned accounts among its lines are left out", ranking, banned.Count);
            return banned;
        }
        catch (Exception e) when (!token.IsCancellationRequested)
        {
            if (last is null)
            {
                logger?.LogWarning(e, "Ranking {Ranking}: the bans could not be read and none is known yet; the ranking is not ready", ranking);
                throw new RankingNotReadyException(e);
            }

            logger?.LogWarning(e, "Ranking {Ranking}: the bans could not be read; it is served leaving out only the {Count} banned accounts known from the last time", ranking, last.Count);
            return last;
        }
    }
}
