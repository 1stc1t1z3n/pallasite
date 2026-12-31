using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Pallasite.Game.Persistence.Entities.Guilds;

/// <summary>
/// A plot a guild owns (docs/design/guilds/guild-land.md). The key decides that a plot has one owner, the unique guild id that a guild has one
/// plot. It goes with its guild (cascade), so a disbanded guild blocks nothing.
/// </summary>
public class GuildLand
{
    /// <summary>The id of the plot in the plot file</summary>
    public uint PlotId { get; set; }

    public uint GuildId { get; set; }
    public DateTime BoughtAt { get; set; }

    /// <summary>The last time a member entered the game, written at most once a day</summary>
    public DateTime LastLoginAt { get; set; }

    /// <summary>Days the realm was up with no member entering the game: at the number of the options the plot is lost</summary>
    public int IdleDays { get; set; }

    /// <summary>The last day <see cref="IdleDays"/> was counted or set to 0 (<see cref="DayOf"/>): a day counts once, restarts or not</summary>
    public int CountedDay { get; set; }

    /// <summary>A day counted further from today than this is not counted on, but set to today (<see cref="ResyncAsync"/>)</summary>
    public const int NearDays = 2;

    public static int DayOf(DateTime utc) => DateOnly.FromDateTime(utc).DayNumber;

    /// <summary>A member of <paramref name="guildId"/> entered the game: the count starts again. Nothing for a guild with no plot</summary>
    public static Task LoginAsync(GameDbContext db, uint guildId, DateTime now, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(db);
        var today = DayOf(now);
        return db.GuildLands.Where(x => x.GuildId == guildId && (x.IdleDays != 0 || x.CountedDay < today))
            .ExecuteUpdateAsync(x => x.SetProperty(l => l.IdleDays, 0).SetProperty(l => l.CountedDay, today).SetProperty(l => l.LastLoginAt, now), token);
    }

    /// <summary>
    /// A day counted more than <see cref="NearDays"/> days from today, ahead or behind (a long stop, or a clock that was wrong), is set to
    /// today without counting. With <see cref="CountAsync"/> counting only near days, two processes whose clocks differ do not count at each look:
    /// the one behind waits for the one ahead, or both only set the day. Returns how many rows were set
    /// </summary>
    public static Task<int> ResyncAsync(GameDbContext db, IReadOnlyList<uint> plots, DateTime now, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(db);
        var today = DayOf(now);
        return db.GuildLands.Where(x => plots.Contains(x.PlotId) && (x.CountedDay > today + NearDays || x.CountedDay < today - NearDays))
            .ExecuteUpdateAsync(x => x.SetProperty(l => l.CountedDay, today), token);
    }

    /// <summary>
    /// Counts today for those of <paramref name="plots"/> not counted today, then returns those with <paramref name="days"/> days or more,
    /// each for <see cref="LoseAsync"/>
    /// </summary>
    public static async Task<List<(uint Plot, uint Guild)>> CountAsync(GameDbContext db, IReadOnlyList<uint> plots, int days, DateTime now,
        CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(db);
        var today = DayOf(now);
        await db.GuildLands.Where(x => plots.Contains(x.PlotId) && x.CountedDay < today && x.CountedDay >= today - NearDays)
            .ExecuteUpdateAsync(x => x.SetProperty(l => l.IdleDays, l => l.IdleDays + 1).SetProperty(l => l.CountedDay, today), token);
        var idle = await db.GuildLands.AsNoTracking().Where(x => plots.Contains(x.PlotId) && x.IdleDays >= days)
            .Select(x => new { x.PlotId, x.GuildId }).ToListAsync(token);
        return idle.Select(x => (x.PlotId, x.GuildId)).ToList();
    }

    /// <summary>
    /// Deletes the plot's row (its buildings go with it) in a transaction under the guild's lock, reading the count again, so a login that
    /// reaches the database first keeps the plot. Returns how many buildings went with it, or null when nothing was deleted now (also when an
    /// attempt whose answer was lost had done it)
    /// </summary>
    public static Task<int?> LoseAsync(GameDbContext db, uint plotId, uint guildId, int days, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(db);
        return TransientFailures.TransactionAsync(db, async () =>
        {
            await Guild.LockAsync(db, guildId, token);
            var buildings = await db.GuildBuildings.CountAsync(x => x.PlotId == plotId, token);
            var deleted = await db.GuildLands.Where(x => x.PlotId == plotId && x.GuildId == guildId && x.IdleDays >= days).ExecuteDeleteAsync(token);
            return deleted == 1 ? buildings : (int?)null;
        }, token);
    }

    public Guild Guild { get; set; } = null!;

    public ICollection<GuildBuilding> Buildings { get; } = [];

    internal static void Configure(EntityTypeBuilder<GuildLand> builder)
    {
        builder.HasKey(x => x.PlotId);
        builder.Property(x => x.PlotId).ValueGeneratedNever();
        builder.HasOne(x => x.Guild).WithOne(x => x.Land).HasForeignKey<GuildLand>(x => x.GuildId).OnDelete(DeleteBehavior.Cascade);
    }

    /// <summary>
    /// Inserts the row if the plot is free, the guild has none and <paramref name="leaderId"/> still owns it. In the caller's
    /// transaction; the guild row is locked first, so a disband or another purchase of the same guild waits for the commit.
    /// </summary>
    internal static async Task<bool> ClaimAsync(GameDbContext db, uint plotId, uint guildId, uint leaderId, DateTime now,
        CancellationToken token)
    {
        // Only the owner buys (IsLeader is the mark of a general, not of the one leader). Asked with an update of the guild's row that changes
        // nothing: it locks the row as Guild.LockAsync does, and reads what is committed now, where a plain read on MySQL sees the snapshot of
        // the transaction's first read (the two reads below have the keys)
        if (await db.Guilds.Where(x => x.Id == guildId && x.OwnerId == leaderId)
                .ExecuteUpdateAsync(x => x.SetProperty(g => g.LadderPoints, g => g.LadderPoints), token) != 1) return false;

        if (await db.GuildLands.AnyAsync(x => x.PlotId == plotId || x.GuildId == guildId, token)) return false;
        var row = db.GuildLands.Add(new GuildLand { PlotId = plotId, GuildId = guildId, BoughtAt = now, LastLoginAt = now, CountedDay = DayOf(now) });
        try
        {
            await db.SaveChangesAsync(token); // seen by a second claim of the same batch
        }
        // the failed write is this row alone and a key is taken. Not by the table's name, which older MySQL and MariaDB leave out
        catch (DbUpdateException e) when (e.Entries is [{ Entity: GuildLand }] && IsDuplicateKey(e.InnerException))
        {
            // another writer committed the plot (or a plot of this guild) between the read above and this insert: refused like the read
            row.State = EntityState.Detached; // EF rolled back to its savepoint, so the rest of the batch goes on
            return false;
        }

        return true;
    }

    /// <summary>By the driver's code: MySQL 1062, PostgreSQL 23505, SQLite 1555 (primary key) and 2067 (unique)</summary>
    private static bool IsDuplicateKey(Exception? e) => e switch
    {
        MySqlConnector.MySqlException m => m.Number == 1062,
        Npgsql.PostgresException n => n.SqlState == "23505",
        Microsoft.Data.Sqlite.SqliteException s => s.SqliteExtendedErrorCode is 1555 or 2067,
        _ => false,
    };
}
