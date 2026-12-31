using Microsoft.EntityFrameworkCore;
using Pallasite.API.Game.Guild;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Pallasite.Game.Persistence.Entities.Guilds;

/// <summary>A building on a plot (docs/design/guilds/guild-land.md). It goes with the plot's row (cascade)</summary>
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

    /// <summary>The level of an altar of power, 0 for any other building: the member limit is read from it</summary>
    public int Level { get; set; }

    /// <summary>The mark of the last change of an alchemist's ore (<see cref="ChangeAsync"/>): a write made again finds its own</summary>
    public uint Ore { get; set; }

    internal static void Configure(EntityTypeBuilder<GuildBuilding> builder)
    {
        builder.HasKey(x => x.Id);
        builder.HasOne<GuildLand>().WithMany(x => x.Buildings).HasForeignKey(x => x.PlotId).OnDelete(DeleteBehavior.Cascade);
    }

    /// <summary>The level of the altar that stands on the guild's plot, 0 without one</summary>
    public static async Task<int> AltarLevelAsync(GameDbContext db, uint guildId, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(db);
        return await db.GuildBuildings.Where(b => db.GuildLands.Any(l => l.PlotId == b.PlotId && l.GuildId == guildId))
            .MaxAsync(b => (int?)b.Level, token) ?? 0;
    }

    /// <summary>
    /// Changes the number of a building (an alchemist's ore) if <paramref name="leaderId"/> still owns the guild, the guild still has the
    /// plot and the row still has <see cref="GuildBuildingChange.From"/>. A write made again after its answer was lost finds its own
    /// <see cref="GuildBuildingChange.Stamp"/> on the row and holds, changing nothing. In the caller's transaction
    /// </summary>
    internal static async Task<bool> ChangeAsync(GameDbContext db, GuildBuildingChange change, uint leaderId, CancellationToken token)
    {
        var (guildId, plotId, id, from, to, stamp) = change;
        if (await db.GuildBuildings.AnyAsync(x => x.Id == id && x.Number == to && x.Ore == stamp, token)) return true;
        if (await db.Guilds.Where(x => x.Id == guildId && x.OwnerId == leaderId)
                .ExecuteUpdateAsync(x => x.SetProperty(g => g.LadderPoints, g => g.LadderPoints), token) != 1) return false;
        if (await db.GuildLands.Where(x => x.PlotId == plotId && x.GuildId == guildId)
                .ExecuteUpdateAsync(x => x.SetProperty(l => l.GuildId, l => l.GuildId), token) != 1) return false;
        return await db.GuildBuildings.Where(x => x.Id == id && x.PlotId == plotId && x.Number == from)
            .ExecuteUpdateAsync(x => x.SetProperty(b => b.Number, to).SetProperty(b => b.Ore, stamp), token) == 1;
    }

    /// <summary>
    /// Inserts the building if <paramref name="leaderId"/> still owns the guild, the guild still has the plot and
    /// <see cref="GuildBuildingClaim.Fits"/> takes it beside what the plot has now. In the caller's transaction; the guild row is locked first.
    /// </summary>
    internal static async Task<bool> ClaimAsync(GameDbContext db, GuildBuildingClaim claim, uint leaderId, CancellationToken token)
    {
        var (guildId, plotId) = (claim.GuildId, claim.PlotId);
        // updates that change nothing: they keep the rows and read what is committed now (see GuildLand.ClaimAsync)
        if (await db.Guilds.Where(x => x.Id == guildId && x.OwnerId == leaderId)
                .ExecuteUpdateAsync(x => x.SetProperty(g => g.LadderPoints, g => g.LadderPoints), token) != 1) return false;
        if (await db.GuildLands.Where(x => x.PlotId == plotId && x.GuildId == guildId)
                .ExecuteUpdateAsync(x => x.SetProperty(l => l.GuildId, l => l.GuildId), token) != 1) return false;
        // This check writes (the values below, then the building): a check of the same unit that comes after it and fails would leave that
        // written, so no other expectation may stand in a unit with this claim
        // MySQL's plain reads do not see what another writer committed after this transaction's first read. Rows this transaction has changed it
        // does see, and a change reads what is committed now: a value there and back (an update to the same value changes nothing there)
        var plot = db.GuildBuildings.Where(x => x.PlotId == plotId);
        await plot.ExecuteUpdateAsync(x => x.SetProperty(b => b.Level, b => b.Level + 1), token);
        await plot.ExecuteUpdateAsync(x => x.SetProperty(b => b.Level, b => b.Level - 1), token);
        if (!claim.Fits(await plot.AsNoTracking().ToListAsync(token))) return false;
        if (claim.AltarLevel > 0)
        {
            // a step of the altar takes a guild level gained since the last one (none at the highest level); the mark is the guild's
            if (await db.Guilds.Where(x => x.Id == guildId && (x.Level > x.AltarStepLevel || x.Level >= GuildConstants.MAX_LEVEL))
                    .ExecuteUpdateAsync(x => x.SetProperty(g => g.AltarStepLevel, g => g.Level), token) != 1) return false;
            await plot.Where(x => x.Level > 0).ExecuteDeleteAsync(token); // the higher altar stands instead of the lower
        }

        db.GuildBuildings.Add(new GuildBuilding { PlotId = plotId, Number = claim.Number, X = claim.X, Y = claim.Y, Turn = claim.Turn, Level = claim.AltarLevel });
        await db.SaveChangesAsync(token); // seen by a second claim of the same batch
        return true;
    }
}

/// <summary>A change of a building's number (<c>WriteBehindQueue.ChangeGuildBuilding</c>); <paramref name="Stamp"/> names this one change</summary>
public sealed record GuildBuildingChange(uint GuildId, uint PlotId, uint Id, uint From, uint To, uint Stamp);

/// <summary>A building a guild asks to have (<c>WriteBehindQueue.ClaimGuildBuilding</c>)</summary>
/// <param name="Fits">Whether the plot takes it beside these buildings; asked in the write's transaction, off the tick: it reads nothing that changes</param>
public sealed record GuildBuildingClaim(uint GuildId, uint PlotId, uint Number, int X, int Y, int Turn, Func<IReadOnlyList<GuildBuilding>, bool> Fits, int AltarLevel = 0);
