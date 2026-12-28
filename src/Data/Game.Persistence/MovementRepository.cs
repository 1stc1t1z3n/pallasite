using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Pallasite.Game.Persistence.Entities;
using Pallasite.Game.Persistence.Entities.Guilds;

namespace Pallasite.Game.Persistence;

/// <summary>One page of the log, newest first: the lines older than <see cref="BeforeId"/> (the last of the page before), from a period when one is given</summary>
public sealed record MovementPage(int Limit = 100, long? BeforeId = null, DateTime? From = null, DateTime? To = null);

/// <summary>
/// Reads of the movement log (read only: nothing here changes a line). What the management API uses. Every read is of one item, or of the
/// players given, and goes by an index; none goes over the whole log.
/// </summary>
public interface IMovementRepository
{
    /// <summary>Where an item came from, who it passed through and where it ended: its lines, oldest first</summary>
    Task<IReadOnlyList<ItemMovement>> GetItemTrailAsync(Guid itemId, int limit = 500, CancellationToken token = default);

    /// <summary>The lines of one item, newest first. The empty id is that of the totals of everybody, not of an item: nothing</summary>
    Task<IReadOnlyList<ItemMovement>> GetItemMovementsAsync(Guid itemId, MovementPage page, CancellationToken token = default);

    /// <summary>The item lines that left or reached these players, newest first</summary>
    Task<IReadOnlyList<ItemMovement>> GetPlayerItemMovementsAsync(IReadOnlyList<uint> playerIds, MovementPage page, CancellationToken token = default);

    /// <summary>Why the yang of these players changed, newest first</summary>
    Task<IReadOnlyList<YangMovement>> GetYangMovementsAsync(IReadOnlyList<uint> playerIds, MovementPage page, CancellationToken token = default);

    /// <summary>The money into and out of one guild's funds, newest first; <paramref name="beforeId"/> is the last move of the page before</summary>
    Task<IReadOnlyList<GuildMoneyMove>> GetGuildMoneyMovesAsync(uint guildId, MovementPage page, Guid? beforeId = null, CancellationToken token = default);

    /// <summary>All the lines of one operation (a trade, an upgrade, a purchase)</summary>
    Task<(IReadOnlyList<ItemMovement> Items, IReadOnlyList<YangMovement> Yang)> GetOperationAsync(Guid operationId,
        CancellationToken token = default);
}

public class MovementRepository(GameDbContext db) : IMovementRepository
{
    public async Task<IReadOnlyList<ItemMovement>> GetItemTrailAsync(Guid itemId, int limit = 500,
        CancellationToken token = default) =>
        await db.ItemMovements.AsNoTracking().Where(x => x.ItemId == itemId).OrderBy(x => x.Id).Take(limit)
            .ToListAsync(token);

    public async Task<IReadOnlyList<ItemMovement>> GetItemMovementsAsync(Guid itemId, MovementPage page, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(page);
        if (itemId == Guid.Empty) return [];
        var lines = db.ItemMovements.AsNoTracking().Where(x => x.ItemId == itemId);
        if (page.BeforeId is { } before) lines = lines.Where(x => x.Id < before);
        if (page.From is { } from) lines = lines.Where(x => x.At >= from);
        if (page.To is { } to) lines = lines.Where(x => x.At < to);
        return await lines.OrderByDescending(x => x.Id).Take(page.Limit).ToListAsync(token);
    }

    /// <summary>
    /// The indexes of a player are by (player, date): the order is by date and then id, and a page goes on from the date of its last line, read by
    /// its key. One query for each player and side, none longer than a page, merged here
    /// </summary>
    public async Task<IReadOnlyList<ItemMovement>> GetPlayerItemMovementsAsync(IReadOnlyList<uint> playerIds, MovementPage page,
        CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(playerIds);
        ArgumentNullException.ThrowIfNull(page);
        DateTime? at = null;
        if (page.BeforeId is { } before)
        {
            at = await db.ItemMovements.Where(x => x.Id == before).Select(x => (DateTime?)x.At).FirstOrDefaultAsync(token);
            if (at is null) return []; // the retention took it, and the older ones with it
        }

        var found = new List<ItemMovement>();
        foreach (var player in playerIds)
        {
            found.AddRange(await SideAsync(db.ItemMovements.AsNoTracking().Where(x => x.FromPlayerId == player)));
            found.AddRange(await SideAsync(db.ItemMovements.AsNoTracking().Where(x => x.ToPlayerId == player)));
        }

        // a line that stays with its owner (an upgrade), or goes between two of the players, is found twice
        return [.. found.DistinctBy(x => x.Id).OrderByDescending(x => x.At).ThenByDescending(x => x.Id).Take(page.Limit)];

        Task<List<ItemMovement>> SideAsync(IQueryable<ItemMovement> lines)
        {
            if (at is { } t) lines = lines.Where(x => x.At <= t && (x.At < t || x.Id < page.BeforeId));
            if (page.From is { } from) lines = lines.Where(x => x.At >= from);
            if (page.To is { } to) lines = lines.Where(x => x.At < to);
            return lines.OrderByDescending(x => x.At).ThenByDescending(x => x.Id).Take(page.Limit).ToListAsync(token);
        }
    }

    public async Task<IReadOnlyList<YangMovement>> GetYangMovementsAsync(IReadOnlyList<uint> playerIds, MovementPage page,
        CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(playerIds);
        ArgumentNullException.ThrowIfNull(page);
        DateTime? at = null;
        if (page.BeforeId is { } before)
        {
            at = await db.YangMovements.Where(x => x.Id == before).Select(x => (DateTime?)x.At).FirstOrDefaultAsync(token);
            if (at is null) return [];
        }

        var found = new List<YangMovement>();
        foreach (var player in playerIds)
        {
            var lines = db.YangMovements.AsNoTracking().Where(x => x.PlayerId == player);
            if (at is { } t) lines = lines.Where(x => x.At <= t && (x.At < t || x.Id < page.BeforeId));
            if (page.From is { } from) lines = lines.Where(x => x.At >= from);
            if (page.To is { } to) lines = lines.Where(x => x.At < to);
            found.AddRange(await lines.OrderByDescending(x => x.At).ThenByDescending(x => x.Id).Take(page.Limit).ToListAsync(token));
        }

        return [.. found.OrderByDescending(x => x.At).ThenByDescending(x => x.Id).Take(page.Limit)];
    }

    public async Task<IReadOnlyList<GuildMoneyMove>> GetGuildMoneyMovesAsync(uint guildId, MovementPage page, Guid? beforeId = null,
        CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(page);
        var moves = db.GuildMoneyMoves.AsNoTracking().Where(x => x.GuildId == guildId);
        if (beforeId is { } before)
        {
            var at = await db.GuildMoneyMoves.Where(x => x.Id == before).Select(x => (DateTime?)x.At).FirstOrDefaultAsync(token);
            if (at is not { } t) return [];
            // the order among moves of one instant is the database's own order of ids: the filter and the sort are both its
            moves = moves.Where(x => x.At <= t && (x.At < t || x.Id.CompareTo(before) < 0));
        }

        if (page.From is { } from) moves = moves.Where(x => x.At >= from);
        if (page.To is { } to) moves = moves.Where(x => x.At < to);
        return await moves.OrderByDescending(x => x.At).ThenByDescending(x => x.Id).Take(page.Limit).ToListAsync(token);
    }

    public async Task<(IReadOnlyList<ItemMovement> Items, IReadOnlyList<YangMovement> Yang)> GetOperationAsync(
        Guid operationId, CancellationToken token = default) =>
        (await db.ItemMovements.AsNoTracking().Where(x => x.OperationId == operationId).OrderBy(x => x.Id)
                .ToListAsync(token),
            await db.YangMovements.AsNoTracking().Where(x => x.OperationId == operationId).OrderBy(x => x.Id)
                .ToListAsync(token));
}

/// <summary>Configuration of the log, section <c>Movements</c></summary>
public class MovementOptions
{
    /// <summary>Lines older than this many days are deleted; 0 (the default) keeps everything and the task does nothing</summary>
    public int RetentionDays { get; set; }

    /// <summary>Lines deleted per statement: small, so the tables are never locked for long</summary>
    public int BatchSize { get; set; } = 2000;

    /// <summary>Between two of those statements: what is left for the writes of the game</summary>
    public TimeSpan Pause { get; set; } = TimeSpan.FromMilliseconds(100);

    public TimeSpan Interval { get; set; } = TimeSpan.FromHours(1);

    /// <summary>The server warns (at start and every interval) when a table holds more lines than this and the retention is off; 0 turns the warning off</summary>
    public long WarnRows { get; set; } = 50_000_000;

    /// <summary>Checked at the start: a wrong number here would delete nothing, or without a stop, and nobody would see it</summary>
    public bool IsValid => RetentionDays is >= 0 and <= MaxRetentionDays && BatchSize > 0 && Pause >= TimeSpan.Zero && Interval > TimeSpan.Zero;

    /// <summary>The same upper limit as the log of the staff (<c>GmCommandLog:RetentionDays</c>): 100 years</summary>
    public const int MaxRetentionDays = 36500;

    public const string Error = "Movements: RetentionDays must be from 0 to 36500 and Pause cannot be negative, and BatchSize and Interval must be above 0";
}

/// <summary>Deletes the old lines of the log in batches; off unless <see cref="MovementOptions.RetentionDays"/> is set</summary>
public sealed class MovementRetentionService(IServiceScopeFactory scopes, IOptions<MovementOptions> options,
    TimeProvider time, ILogger<MovementRetentionService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (options.Value.RetentionDays > 0) logger.LogInformation("Item and yang movements are kept for {Days} days (Movements:RetentionDays); older ones are deleted for good", options.Value.RetentionDays);
        else logger.LogInformation("Item and yang movements are kept for ever (Movements:RetentionDays is 0)");
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await WarnWhenBigAsync(stoppingToken);
                await PurgeAsync(stoppingToken);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                logger.LogError(e, "Purging the movement log failed; trying again at the next interval");
            }

            try
            {
                await Task.Delay(options.Value.Interval, time, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    /// <summary>Lines are only ever added, so the span of the ids (two reads of the key, never a COUNT) is the size</summary>
    internal async Task<long> WarnWhenBigAsync(CancellationToken token)
    {
        var o = options.Value;
        if (o.WarnRows <= 0) return 0;
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
        var items = await SpanAsync(db.ItemMovements.Select(x => x.Id), token);
        var yang = await SpanAsync(db.YangMovements.Select(x => x.Id), token);
        if (Math.Max(items, yang) > o.WarnRows)
        {
            logger.LogWarning(
                "The movement log is big: about {Items} item lines and {Yang} yang lines (Movements:WarnRows {Limit}); retention is {Retention}. Set Movements:RetentionDays to keep it small",
                items, yang, o.WarnRows, o.RetentionDays > 0 ? $"{o.RetentionDays} days" : "off");
        }

        return Math.Max(items, yang);
    }

    private static async Task<long> SpanAsync(IQueryable<long> ids, CancellationToken token) =>
        await ids.AnyAsync(token) ? await ids.MaxAsync(token) - await ids.MinAsync(token) + 1 : 0;

    /// <summary>
    /// Deletes the lines older than the retention, a batch at a time and with a pause between two, so that turning it on with a year of lines
    /// behind does not take the database for itself; returns how many. Stopping in the middle is fine: the next run goes on from there.
    /// </summary>
    internal async Task<int> PurgeAsync(CancellationToken token)
    {
        var o = options.Value;
        if (o.RetentionDays <= 0) return 0;
        var limit = time.GetUtcNow().UtcDateTime.AddDays(-o.RetentionDays);
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
        // the oldest lines by id, no index on the date: the ones of them older than the limit (O(batch), never a scan)
        var total = await DeleteAsync(async () =>
        {
            var head = await db.ItemMovements.OrderBy(x => x.Id).Select(x => new { x.Id, x.At }).Take(o.BatchSize).ToListAsync(token);
            var ids = head.TakeWhile(x => x.At < limit).Select(x => x.Id).ToList();
            return ids.Count == 0 ? 0 : await db.ItemMovements.Where(x => ids.Contains(x.Id)).ExecuteDeleteAsync(token);
        });
        total += await DeleteAsync(async () =>
        {
            var head = await db.YangMovements.OrderBy(x => x.Id).Select(x => new { x.Id, x.At }).Take(o.BatchSize).ToListAsync(token);
            var ids = head.TakeWhile(x => x.At < limit).Select(x => x.Id).ToList();
            return ids.Count == 0 ? 0 : await db.YangMovements.Where(x => ids.Contains(x.Id)).ExecuteDeleteAsync(token);
        });
        if (total > 0) logger.LogInformation("Movement log: {Count} lines older than {Days} days deleted", total, o.RetentionDays);
        return total;

        Task<int> DeleteAsync(Func<Task<int>> batch) => BatchedDelete.RunAsync(batch, o.BatchSize, o.Pause, time, token);
    }
}

/// <summary>Deletes many old lines in small statements, off the tick and with a pause between two</summary>
internal static class BatchedDelete
{
    /// <param name="batch">Deletes at most <paramref name="size"/> lines and says how many; fewer is the end</param>
    /// <param name="size">The size of a full batch</param>
    /// <param name="pause">Between two batches, for the writes of the game</param>
    /// <param name="time">Clock of the pause</param>
    /// <param name="token">Stopping: what is deleted stays deleted</param>
    public static async Task<int> RunAsync(Func<Task<int>> batch, int size, TimeSpan pause, TimeProvider time, CancellationToken token)
    {
        var total = 0;
        while (true)
        {
            var deleted = await batch();
            total += deleted;
            if (deleted < size) return total;
            await Task.Delay(pause, time, token);
        }
    }
}
