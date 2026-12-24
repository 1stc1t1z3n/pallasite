using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Pallasite.API.Features;
using Pallasite.Game.Management;
using Pallasite.Game.Persistence;
using Pallasite.Game.Persistence.Entities;

namespace Pallasite.Game.Features;

/// <summary>The numbers of one feature (AR-04): every statement has its id, which only the core gives</summary>
internal sealed partial class Scores(string feature, IServiceScopeFactory scopes, ILogger<Scores> logger, ScoreWrites? writes = null) : IScores
{
    private const int Tries = 3;
    private const int LoggedChanges = 16; // what a failure puts in the log: the rest is counted
    private const int BannedMargin = 100; // lines read besides the ones asked for, so that leaving out the banned does not shorten the list

    private readonly ConcurrentDictionary<string, HashSet<Guid>> _banned = new(); // by list, of the last read that worked

    public Task<bool> AddAsync(IReadOnlyCollection<ScoreChange> changes, CancellationToken token = default) => AddAsync(changes, [], token);

    public Task<bool> AddAsync(IReadOnlyCollection<ScoreChange> changes, IReadOnlyCollection<ScoreEntry> entries, CancellationToken token = default)
    {
        var write = AddCoreAsync(changes, entries, token);
        return writes is null ? write : writes.TrackAsync(write); // a stop of the server waits for it (ScoreWrites)
    }

    private async Task<bool> AddCoreAsync(IReadOnlyCollection<ScoreChange> changes, IReadOnlyCollection<ScoreEntry> entries, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(changes);
        ArgumentNullException.ThrowIfNull(entries);
        foreach (var entry in entries) CheckList(entry.List);
        foreach (var change in changes)
        {
            CheckList(change.List);
            if (change.Op == ScoreOp.RaiseTo) CheckList(change.From!);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(change.Add, ScoreChange.MaxValue);
            ArgumentOutOfRangeException.ThrowIfLessThan(change.Add, change.Op == ScoreOp.Add ? -ScoreChange.MaxValue : 0);
            ArgumentOutOfRangeException.ThrowIfNegative(change.Start);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(change.Start, ScoreChange.MaxValue);
        }

        ArgumentOutOfRangeException.ThrowIfGreaterThan(changes.Count + entries.Count, ScoreChange.MaxChanges);
        if (changes.Count == 0 && entries.Count == 0) return true;
        // always in the same order: two matches that end together lock the rows one after the other, not crossed
        // (a raise reads the lists the others changed: it goes after them)
        var ordered = changes.OrderBy(x => x.Op == ScoreOp.RaiseTo).ThenBy(x => x.List, StringComparer.Ordinal).ThenBy(x => x.PlayerId).ToArray();
        var recent = entries.OrderBy(x => x.List, StringComparer.Ordinal).ThenBy(x => x.PlayerId).ToArray();
        var committing = false;
        for (var attempt = 1; ; attempt++)
        {
            committing = false; // a try that was refused for a transient reason at its commit did nothing
            try
            {
                await Task.Run(() => AddOnceAsync(ordered, recent, () => committing = true, token), token); // SQLite does its I/O on the thread that calls
                return true;
            }
            catch (Exception e) when (e is not OperationCanceledException || !token.IsCancellationRequested)
            {
                // a row that somebody else inserted first ends here too: the next try finds it. A commit that failed is not tried
                // again: the database may have done it, and the points would count twice. Unless it refused for a transient reason (a deadlock, a busy
                // database): that outcome is certain, nothing was written
                if (attempt < Tries && (!committing || TransientFailures.IsTransient(e)))
                {
                    await Task.Delay(TimeSpan.FromMilliseconds(50 * attempt), token);
                    continue;
                }

                logger.LogError(e, "The scores of {Feature} were not saved{Maybe}: {Changes}", feature,
                    committing ? " (or were: the commit gave no answer)" : "", string.Join(", ", ordered.Take(LoggedChanges)) + (ordered.Length > LoggedChanges ? $" and {ordered.Length - LoggedChanges} more" : ""));
                return false;
            }
        }
    }

    private async Task AddOnceAsync(ScoreChange[] changes, ScoreEntry[] entries, Action committing, CancellationToken token)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
        await using var transaction = await db.Database.BeginTransactionAsync(token);
        foreach (var (list, playerId, add, start, op, from) in changes)
        {
            var row = db.PlayerScores.Where(x => x.Feature == feature && x.List == list && x.PlayerId == playerId);
            int updated, inserted;
            switch (op)
            {
                case ScoreOp.Set:
                    updated = await row.ExecuteUpdateAsync(s => s.SetProperty(x => x.Value, add), token);
                    inserted = add;
                    break;
                case ScoreOp.RaiseTo:
                    var other = await db.PlayerScores.Where(x => x.Feature == feature && x.List == from && x.PlayerId == playerId)
                        .Select(x => (int?)x.Value).FirstOrDefaultAsync(token);
                    if (other is not { } wanted) continue; // nothing to raise to
                    updated = await row.ExecuteUpdateAsync(s => s.SetProperty(x => x.Value, x => x.Value < wanted ? wanted : x.Value), token);
                    inserted = wanted;
                    break;
                default:
                    updated = await row.ExecuteUpdateAsync(s => s.SetProperty(x => x.Value, x =>
                        x.Value + add < 0 ? 0 : x.Value + add > ScoreChange.MaxValue ? ScoreChange.MaxValue : x.Value + add), token);
                    inserted = Math.Clamp(start + add, 0, ScoreChange.MaxValue);
                    break;
            }

            if (updated > 0 || await row.AnyAsync(token)) continue; // a database may answer 0 for a row that did not change
            if (!await db.Players.AnyAsync(x => x.Id == playerId, token)) continue; // deleted meanwhile

            db.PlayerScores.Add(new PlayerScore { Feature = feature, List = list, PlayerId = playerId, Value = inserted });
            await db.SaveChangesAsync(token);
        }

        var now = DateTime.UtcNow;
        foreach (var (list, playerId, otherId, points, result) in entries)
        {
            if (!await db.Players.AnyAsync(x => x.Id == playerId, token)) continue; // deleted meanwhile
            db.PlayerScoreEntries.Add(new PlayerScoreEntry
            {
                Feature = feature, List = list, PlayerId = playerId, OtherId = otherId, At = now, Points = points, Outcome = result
            });
            await db.SaveChangesAsync(token);
            // the oldest beyond the newest ones go: one range of the index (feature, list, player, id)
            var rows = db.PlayerScoreEntries.Where(x => x.Feature == feature && x.List == list && x.PlayerId == playerId);
            var oldest = await rows.OrderByDescending(x => x.Id).Skip(ScoreEntry.Keep).Select(x => (long?)x.Id).FirstOrDefaultAsync(token);
            if (oldest is { } last) await rows.Where(x => x.Id <= last).ExecuteDeleteAsync(token);
        }

        committing();
        await transaction.CommitAsync(CancellationToken.None); // all is written: a stop now would leave the answer unknown
    }

    public Task<IReadOnlyList<ScoreRecord>> RecentAsync(uint playerId, string list, CancellationToken token = default)
    {
        CheckList(list);
        return Task.Run<IReadOnlyList<ScoreRecord>>(async () =>
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
            // one query: the other character is read in it, not one read for each entry
            var rows = await db.PlayerScoreEntries.AsNoTracking().Where(x => x.Feature == feature && x.List == list && x.PlayerId == playerId)
                .OrderByDescending(x => x.Id).Take(ScoreEntry.Keep)
                .Select(x => new
                {
                    x.At, x.OtherId, x.Points, x.Outcome,
                    Name = db.Players.Where(p => p.Id == x.OtherId).Select(p => p.Name).FirstOrDefault(),
                    Level = db.Players.Where(p => p.Id == x.OtherId).Select(p => (byte?)p.Level).FirstOrDefault(),
                }).ToListAsync(token);
            return [.. rows.Select(x => new ScoreRecord(DateTime.SpecifyKind(x.At, DateTimeKind.Utc), x.OtherId, x.Name ?? "", x.Level ?? 0, x.Points, x.Outcome))];
        }, token);
    }

    public Task<IReadOnlyDictionary<string, int>> GetAsync(uint playerId, CancellationToken token = default) =>
        Task.Run<IReadOnlyDictionary<string, int>>(async () =>
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
            return await db.PlayerScores.AsNoTracking().Where(x => x.PlayerId == playerId && x.Feature == feature)
                .ToDictionaryAsync(x => x.List, x => x.Value, token);
        }, token);

    public Task<IReadOnlyList<ScoreLine>> TopAsync(ScoreQuery query, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        CheckList(query.List);
        if (query.AtLeastIn is not null) CheckList(query.AtLeastIn);
        ArgumentOutOfRangeException.ThrowIfLessThan(query.Count, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(query.Count, ScoreQuery.MaxCount);
        return Task.Run<IReadOnlyList<ScoreLine>>(async () =>
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
            var (list, min, max, needs, atLeast) = (query.List, query.MinLevel, query.MaxLevel, query.AtLeastIn, query.AtLeast);
            var rows = db.PlayerScores.AsNoTracking().Where(x => x.Feature == feature && x.List == list &&
                                                                 x.Player.Level >= min && x.Player.Level <= max &&
                                                                 !db.PermissionUsers.Any(u => u.PlayerId == x.PlayerId));
            if (needs is not null)
            {
                rows = rows.Where(x => db.PlayerScores.Any(y =>
                    y.Feature == feature && y.List == needs && y.PlayerId == x.PlayerId && y.Value >= atLeast));
            }

            var best = await rows.OrderByDescending(x => x.Value).ThenBy(x => x.PlayerId).Take(query.Count + BannedMargin)
                .Select(x => new { x.PlayerId, x.Player.Name, x.Player.Level, x.Value, x.Player.AccountId, Class = x.Player.PlayerClass,
                    Guild = db.GuildMembers.Where(m => m.PlayerId == x.PlayerId).Select(m => m.Guild.Name).FirstOrDefault() }).ToListAsync(token);
            var banned = _banned[list] = await RankingBans.AmongAsync(scope.ServiceProvider, $"{feature}/{list}", best.Select(x => x.AccountId),
                _banned.GetValueOrDefault(list), logger, token);
            return [.. best.Where(x => !banned.Contains(x.AccountId)).Take(query.Count)
                .Select((x, i) => new ScoreLine(i + 1, x.PlayerId, x.Name, x.Level, x.Value, x.Class, x.Guild ?? ""))];
        }, token);
    }

    private static void CheckList(string list)
    {
        ArgumentNullException.ThrowIfNull(list);
        if (!ValidList().IsMatch(list)) throw new ArgumentException($"'{list}' is not the name of a list (1 to 32 of a-z 0-9 - _ .)");
    }

    [GeneratedRegex(@"^[a-z0-9._-]{1,32}\z")]
    private static partial Regex ValidList();
}

/// <summary>The services as a class of one feature sees them: the same ones, and <see cref="IScores"/> with its own name</summary>
internal sealed class FeatureServices(string feature, IServiceProvider services) : IKeyedServiceProvider
{
    public object? GetKeyedService(Type serviceType, object? serviceKey) => ((IKeyedServiceProvider)services).GetKeyedService(serviceType, serviceKey);

    public object GetRequiredKeyedService(Type serviceType, object? serviceKey) =>
        ((IKeyedServiceProvider)services).GetRequiredKeyedService(serviceType, serviceKey);

    public object? GetService(Type serviceType) => serviceType == typeof(IScores)
        ? new Scores(feature, services.GetRequiredService<IServiceScopeFactory>(), services.GetRequiredService<ILogger<Scores>>(), services.GetService<ScoreWrites>())
        : services.GetService(serviceType);
}
