using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Pallasite.Game.Persistence;

/// <summary>
/// The migration <c>AddStorageCellIndex</c> parks an item that shared a cell with an older one outside the grid (a cell of 1,000,001 or
/// more). A migration has no logger, so this says so at every start while any is left (docs/guide/guides/storage-parked-items.md).
/// </summary>
public static class ParkedStorageItems
{
    /// <summary>The first cell a parked item can have; the grid has 135 at most</summary>
    public const uint FirstParkedCell = 1_000_001;

    /// <summary>After <c>MigrateAsync</c>: one warning line with the number of parked items, if there are any</summary>
    public static async Task<int> LogAsync(this GameDbContext db, ILogger logger, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(logger);
        var parked = await db.StorageItems.AsNoTracking().CountAsync(x => x.Position >= FirstParkedCell, cancellationToken);
        if (parked > 0)
        {
            logger.LogWarning("{Count} storage items are parked outside the grid (cell {Cell} and up) and are not shown to the players: see docs/guide/guides/storage-parked-items.md",
                parked, FirstParkedCell);
        }

        return parked;
    }
}
