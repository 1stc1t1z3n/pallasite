using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Pallasite.Game.Persistence.Entities.Guilds;

/// <summary>
/// A plot a guild owns (docs/design/guild-land.md). The key decides that a plot has one owner, the unique guild id that a guild has one
/// plot. It goes with its guild (cascade), so a disbanded guild blocks nothing.
/// </summary>
public class GuildLand
{
    /// <summary>The id of the plot in the plot file</summary>
    public uint PlotId { get; set; }

    public uint GuildId { get; set; }
    public DateTime BoughtAt { get; set; }

    /// <summary>For the loss of an unused plot (a later change): not read yet</summary>
    public DateTime LastLoginAt { get; set; }

    /// <summary>For the loss of an unused plot (a later change): not read yet</summary>
    public int IdleDays { get; set; }

    public Guild Guild { get; set; } = null!;

    internal static void Configure(EntityTypeBuilder<GuildLand> builder)
    {
        builder.HasKey(x => x.PlotId);
        builder.Property(x => x.PlotId).ValueGeneratedNever();
        builder.HasOne(x => x.Guild).WithOne(x => x.Land).HasForeignKey<GuildLand>(x => x.GuildId).OnDelete(DeleteBehavior.Cascade);
    }

    /// <summary>
    /// Inserts the row if the plot is free, the guild has none and <paramref name="leaderId"/> still leads it. In the caller's
    /// transaction; the guild row is locked first, so a disband or another purchase of the same guild waits for the commit.
    /// </summary>
    internal static async Task<bool> ClaimAsync(GameDbContext db, uint plotId, uint guildId, uint leaderId, DateTime now,
        CancellationToken token)
    {
        if (await Guild.LockAsync(db, guildId, token) != 1) return false;
        // the leader is asked with an update that changes nothing: it reads what is committed now and keeps the row. A plain read on MySQL
        // sees the snapshot of the transaction's first read, older than the wait for the lock above (the two reads below have the keys)
        if (await db.GuildMembers.Where(x => x.GuildId == guildId && x.PlayerId == leaderId && x.IsLeader)
                .ExecuteUpdateAsync(x => x.SetProperty(m => m.IsLeader, m => m.IsLeader), token) != 1) return false;
        if (await db.GuildLands.AnyAsync(x => x.PlotId == plotId || x.GuildId == guildId, token)) return false;
        var row = db.GuildLands.Add(new GuildLand { PlotId = plotId, GuildId = guildId, BoughtAt = now, LastLoginAt = now });
        try
        {
            await db.SaveChangesAsync(token); // seen by a second claim of the same batch
        }
        catch (DbUpdateException e) when (IsTaken(e.InnerException))
        {
            // another writer committed the plot (or a plot of this guild) between the read above and this insert: refused like the read
            row.State = EntityState.Detached; // EF rolled back to its savepoint, so the rest of the batch goes on
            return false;
        }

        return true;
    }

    /// <summary>A key of this table is taken. By the driver's code and the table: MySQL 1062, PostgreSQL 23505, SQLite 19</summary>
    private static bool IsTaken(Exception? e) => e switch
    {
        MySqlConnector.MySqlException m => m.Number == 1062 && m.Message.Contains("GuildLands", StringComparison.OrdinalIgnoreCase),
        Npgsql.PostgresException n => n.SqlState == "23505" && string.Equals(n.TableName, "GuildLands", StringComparison.OrdinalIgnoreCase),
        Microsoft.Data.Sqlite.SqliteException s => s.SqliteErrorCode == 19 && s.Message.Contains("GuildLands.", StringComparison.Ordinal),
        _ => false,
    };
}
