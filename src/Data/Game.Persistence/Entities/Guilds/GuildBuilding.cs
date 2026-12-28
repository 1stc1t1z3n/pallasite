using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Pallasite.Game.Persistence.Entities.Guilds;

/// <summary>A building on a plot (docs/design/guild-land.md). It goes with the plot's row (cascade)</summary>
public class GuildBuilding
{
    public uint Id { get; set; }
    public uint PlotId { get; set; }

    /// <summary>The number of the building in the building file</summary>
    public uint Number { get; set; }

    /// <summary>Its middle, in centimetres from the map's corner</summary>
    public int X { get; set; }

    public int Y { get; set; }

    /// <summary>The turn about the vertical, in degrees; the other two are the file's</summary>
    public int Turn { get; set; }

    /// <summary>For the altar of power (a later change): not read yet</summary>
    public int Level { get; set; }

    /// <summary>For the alchemist (a later change): not read yet</summary>
    public uint Ore { get; set; }

    internal static void Configure(EntityTypeBuilder<GuildBuilding> builder)
    {
        builder.HasKey(x => x.Id);
        builder.HasOne<GuildLand>().WithMany().HasForeignKey(x => x.PlotId).OnDelete(DeleteBehavior.Cascade);
    }

    /// <summary>
    /// Inserts the building if <paramref name="leaderId"/> still owns the guild, the guild still has the plot, no building of
    /// <paramref name="sameGroup"/> stands there and, when <paramref name="needed"/> names some, one of them does. In the caller's
    /// transaction; the guild row is locked first.
    /// </summary>
    internal static async Task<bool> ClaimAsync(GameDbContext db, GuildBuildingClaim claim, uint leaderId, CancellationToken token)
    {
        var (guildId, plotId) = (claim.GuildId, claim.PlotId);
        // updates that change nothing: they keep the rows and read what is committed now (see GuildLand.ClaimAsync)
        if (await db.Guilds.Where(x => x.Id == guildId && x.OwnerId == leaderId)
                .ExecuteUpdateAsync(x => x.SetProperty(g => g.LadderPoints, g => g.LadderPoints), token) != 1) return false;
        if (await db.GuildLands.Where(x => x.PlotId == plotId && x.GuildId == guildId)
                .ExecuteUpdateAsync(x => x.SetProperty(l => l.GuildId, l => l.GuildId), token) != 1) return false;
        // plain reads: only the owner builds, one request at a time, so no other writer of this plot's buildings runs beside this one
        var (same, needed) = (claim.SameGroup, claim.Needed);
        if (same.Count > 0 && await db.GuildBuildings.AnyAsync(x => x.PlotId == plotId && same.Contains(x.Number), token)) return false;
        if (needed.Count > 0 && !await db.GuildBuildings.AnyAsync(x => x.PlotId == plotId && needed.Contains(x.Number), token)) return false;
        db.GuildBuildings.Add(new GuildBuilding { PlotId = plotId, Number = claim.Number, X = claim.X, Y = claim.Y, Turn = claim.Turn });
        await db.SaveChangesAsync(token); // seen by a second claim of the same batch
        return true;
    }
}

/// <summary>A building a guild asks to have (<c>WriteBehindQueue.ClaimGuildBuilding</c>)</summary>
/// <param name="SameGroup">Numbers of which none may stand on the plot</param>
/// <param name="Needed">Numbers of which one has to stand there; none named, none needed</param>
public sealed record GuildBuildingClaim(uint GuildId, uint PlotId, uint Number, int X, int Y, int Turn, IReadOnlyList<uint> SameGroup, IReadOnlyList<uint> Needed);
