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
        var row = db.GuildLands.Add(new GuildLand { PlotId = plotId, GuildId = guildId, BoughtAt = now, LastLoginAt = now });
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
