using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Pallasite.API;

namespace Pallasite.Game.Management;

/// <summary>Who a public ranking leaves out</summary>
internal static class RankingBans
{
    /// <summary>The longest a ranking waits for the auth database</summary>
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(2);

    /// <summary>
    /// Of these accounts, the banned ones. The sanctions belong to the auth server, so they are asked for apart, once per read of a ranking. Without
    /// an answer the ranking goes out all the same, with the ones known from the last time: the log says so.
    /// </summary>
    public static async Task<HashSet<Guid>> AmongAsync(IServiceProvider services, string ranking, IEnumerable<Guid> accounts, HashSet<Guid> last,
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
            logger?.LogWarning(e, "Ranking {Ranking}: the bans could not be read; it is served leaving out only the {Count} banned accounts known from the last time", ranking, last.Count);
            return last;
        }
    }
}
