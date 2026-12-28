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
        if (await db.Guilds.Where(x => x.Id == guildId)
                .ExecuteUpdateAsync(x => x.SetProperty(g => g.MaxMemberCount, g => g.MaxMemberCount), token) != 1) return false;
        if (!await db.GuildMembers.AnyAsync(x => x.GuildId == guildId && x.PlayerId == leaderId && x.IsLeader, token)) return false;
        if (await db.GuildLands.AnyAsync(x => x.PlotId == plotId || x.GuildId == guildId, token)) return false;
        db.GuildLands.Add(new GuildLand { PlotId = plotId, GuildId = guildId, BoughtAt = now, LastLoginAt = now });
        await db.SaveChangesAsync(token); // seen by a second claim of the same batch
        return true;
    }
}
