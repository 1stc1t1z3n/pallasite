using Microsoft.EntityFrameworkCore;
using Pallasite.Game.Persistence.Entities;

namespace Pallasite.Game.Persistence;

/// <summary>Who asks for a hold, which says what a listing must be for it to be given</summary>
public enum MarketHoldKind : byte
{
    /// <summary>The seller takes an open listing off the market</summary>
    Withdraw = 0,

    /// <summary>The owner of a box row collects it</summary>
    Collect = 1,
}

/// <summary>A listing that the job has just moved to the box</summary>
public sealed record MarketEnded(uint Number, uint Vnum, byte Count, Guid AccountId, uint PlayerId);

/// <summary>
/// The reads of the player market and its hold. The hold is a short transaction of its own, outside the write queue and off the tick
/// (ADR-003, "When a flow may go to the database"): one conditional update that answers "yours" or "not yours" before anything is changed.
/// Everything else is written through <see cref="WriteBehindQueue"/>.
/// </summary>
public interface IMarketRepository
{
    /// <summary>The clock that holds and ends use: the database's, so two processes agree</summary>
    Task<DateTime> NowAsync();

    /// <summary>
    /// Takes a listing for <paramref name="holder"/> for <paramref name="holdSeconds"/>: the row, or null when somebody else holds
    /// it, it is not open for this kind of request, or it is not there. A hold that is forgotten is void after its time.
    /// </summary>
    Task<MarketListing?> TryHoldAsync(uint number, Guid holder, MarketHoldKind kind, Guid accountId, int holdSeconds);

    /// <summary>Lets a hold go (nothing was done with the listing). Another holder's hold is not touched.</summary>
    Task ReleaseAsync(uint number, Guid holder);

    /// <summary>What the account has on sale, oldest first (reads what was queued before)</summary>
    Task<IReadOnlyList<MarketListing>> SellingAsync(Guid accountId);

    /// <summary>What waits in the box of the account (reads what was queued before)</summary>
    Task<IReadOnlyList<MarketListing>> BoxAsync(Guid accountId);

    /// <summary>The listings on sale, and with the box rows the things the account has in the market</summary>
    Task<(int Listings, int Things)> CountAsync(Guid accountId);

    /// <summary>The number the database gave to the listing of an item (once its unit is committed)</summary>
    Task<uint?> NumberOfAsync(Guid itemId);

    Task<long> BalanceAsync(Guid accountId);

    /// <summary>Moves up to <paramref name="batch"/> listings whose time is over to the box of their sellers; idempotent</summary>
    Task<IReadOnlyList<MarketEnded>> EndExpiredAsync(int batch);
}

public sealed class MarketRepository(GameDbContext db, WriteBehindQueue writeBehind, TimeProvider time) : IMarketRepository
{
    public async Task<DateTime> NowAsync()
    {
        if (db.Database.IsSqlite()) return time.GetUtcNow().UtcDateTime; // one file, one machine
        var sql = db.Database.IsNpgsql() ? "SELECT (now() at time zone 'utc') AS \"Value\"" : "SELECT UTC_TIMESTAMP(6) AS Value";
        return DateTime.SpecifyKind(await db.Database.SqlQueryRaw<DateTime>(sql).SingleAsync(), DateTimeKind.Utc);
    }

    public async Task<MarketListing?> TryHoldAsync(uint number, Guid holder, MarketHoldKind kind, Guid accountId, int holdSeconds)
    {
        var now = await NowAsync();
        var until = now.AddSeconds(holdSeconds);
        var rows = db.MarketListings.Where(x => x.Number == number);
        rows = kind == MarketHoldKind.Withdraw
            ? rows.Where(x => x.SellerAccountId == accountId && x.EndsAt > now &&
                              (x.State == MarketState.Open || (x.State == MarketState.Held && x.HeldUntil < now)))
            : rows.Where(x => x.OwnerAccountId == accountId && x.State == MarketState.Box &&
                              (x.HeldBy == null || x.HeldUntil < now));
        var won = await rows.ExecuteUpdateAsync(s => s
            .SetProperty(x => x.HeldBy, (Guid?)holder).SetProperty(x => x.HeldUntil, (DateTime?)until)
            .SetProperty(x => x.State, x => x.State == MarketState.Box ? MarketState.Box : MarketState.Held));
        if (won != 1) return null;
        return await db.MarketListings.AsNoTracking().FirstOrDefaultAsync(x => x.Number == number && x.HeldBy == holder);
    }

    public async Task ReleaseAsync(uint number, Guid holder) =>
        await db.MarketListings.Where(x => x.Number == number && x.HeldBy == holder).ExecuteUpdateAsync(s => s
            .SetProperty(x => x.State, x => x.State == MarketState.Held ? MarketState.Open : x.State)
            .SetProperty(x => x.HeldBy, (Guid?)null).SetProperty(x => x.HeldUntil, (DateTime?)null));

    public async Task<IReadOnlyList<MarketListing>> SellingAsync(Guid accountId)
    {
        await writeBehind.FlushAsync();
        return await db.MarketListings.AsNoTracking()
            .Where(x => x.SellerAccountId == accountId && x.State != MarketState.Box).OrderBy(x => x.Number).ToListAsync();
    }

    public async Task<IReadOnlyList<MarketListing>> BoxAsync(Guid accountId)
    {
        await writeBehind.FlushAsync();
        return await db.MarketListings.AsNoTracking()
            .Where(x => x.OwnerAccountId == accountId && x.State == MarketState.Box).OrderBy(x => x.Number).ToListAsync();
    }

    public async Task<(int Listings, int Things)> CountAsync(Guid accountId)
    {
        await writeBehind.FlushAsync();
        var listings = await db.MarketListings.CountAsync(x => x.SellerAccountId == accountId && x.State != MarketState.Box);
        var boxed = await db.MarketListings.CountAsync(x => x.OwnerAccountId == accountId && x.State == MarketState.Box);
        return (listings, listings + boxed);
    }

    public async Task<uint?> NumberOfAsync(Guid itemId)
    {
        await writeBehind.FlushAsync();
        return await db.MarketListings.AsNoTracking().Where(x => x.ItemId == itemId).Select(x => (uint?)x.Number)
            .FirstOrDefaultAsync();
    }

    public async Task<long> BalanceAsync(Guid accountId)
    {
        await writeBehind.FlushAsync();
        return await db.MarketBalances.AsNoTracking().Where(x => x.AccountId == accountId).Select(x => x.Yang)
            .FirstOrDefaultAsync();
    }

    public async Task<IReadOnlyList<MarketEnded>> EndExpiredAsync(int batch)
    {
        var now = await NowAsync();
        var due = await db.MarketListings.AsNoTracking()
            .Where(x => x.EndsAt <= now && (x.State == MarketState.Open || (x.State == MarketState.Held && x.HeldUntil < now)))
            .OrderBy(x => x.EndsAt).Take(batch).Select(x => new { x.Number, x.Vnum, x.Count, x.SellerAccountId, x.SellerPlayerId })
            .ToListAsync();
        var ended = new List<MarketEnded>(due.Count);
        foreach (var row in due)
        {
            var (number, seller) = (row.Number, row.SellerAccountId);
            // the same condition again: a purchase or a withdrawal may have taken the row since it was read
            var changed = await db.MarketListings.Where(x => x.Number == number && x.EndsAt <= now &&
                                                             (x.State == MarketState.Open ||
                                                              (x.State == MarketState.Held && x.HeldUntil < now)))
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.State, MarketState.Box)
                    .SetProperty(x => x.OwnerAccountId, (Guid?)seller).SetProperty(x => x.BoxReason, MarketBoxReason.Expired)
                    .SetProperty(x => x.HeldBy, (Guid?)null).SetProperty(x => x.HeldUntil, (DateTime?)null));
            if (changed == 1) ended.Add(new MarketEnded(row.Number, row.Vnum, row.Count, seller, row.SellerPlayerId));
        }

        return ended;
    }
}
