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

    /// <summary>A buyer takes an open listing, visible to everybody, at the price he saw</summary>
    Buy = 2,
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
    Task<MarketListing?> TryHoldAsync(uint number, Guid holder, MarketHoldKind kind, Guid accountId, int holdSeconds, long price = 0);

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

    /// <summary>Holds of the account that are open now (any of its characters): they are limited per account</summary>
    Task<int> OpenHoldsAsync(Guid accountId);

    /// <summary>
    /// First step of collecting yang: takes up to <paramref name="yang"/> out of the balance (<c>Yang - x where Yang >= x</c>) and writes
    /// the take, in one short transaction. Null when the balance has less.
    /// </summary>
    Task<MarketTake?> TakeAsync(Guid accountId, long yang, int seconds);

    /// <summary>The take could not be paid (nothing was done with it): it goes back to the balance at once, once</summary>
    Task<bool> ReturnTakeAsync(Guid takeId);

    /// <summary>Gives back the takes whose time is over; each one once, also from two processes. Returns how many yang came back.</summary>
    Task<int> ReturnExpiredTakesAsync(int batch);

    Task<long> BalanceAsync(Guid accountId);

    /// <summary>Moves up to <paramref name="batch"/> listings whose time is over to the box of their sellers; idempotent</summary>
    Task<IReadOnlyList<MarketEnded>> EndExpiredAsync(int batch);
}

public sealed class MarketRepository(GameDbContext db, WriteBehindQueue writeBehind, TimeProvider time) : IMarketRepository
{
    public Task<DateTime> NowAsync() => NowOfAsync(db, time);

    /// <summary>The clock of the database (one clock for every process); on SQLite, one file and one machine, the time provider</summary>
    internal static async Task<DateTime> NowOfAsync(GameDbContext db, TimeProvider time)
    {
        if (db.Database.IsSqlite()) return time.GetUtcNow().UtcDateTime;
        var sql = db.Database.IsNpgsql() ? "SELECT (now() at time zone 'utc') AS \"Value\"" : "SELECT UTC_TIMESTAMP(6) AS Value";
        return DateTime.SpecifyKind(await db.Database.SqlQueryRaw<DateTime>(sql).SingleAsync(), DateTimeKind.Utc);
    }

    public async Task<MarketListing?> TryHoldAsync(uint number, Guid holder, MarketHoldKind kind, Guid accountId, int holdSeconds,
        long price = 0)
    {
        var now = await NowAsync();
        var until = now.AddSeconds(holdSeconds);
        var rows = db.MarketListings.Where(x => x.Number == number);
        rows = kind switch
        {
            MarketHoldKind.Withdraw => rows.Where(x => x.SellerAccountId == accountId && x.EndsAt > now &&
                                                       (x.State == MarketState.Open || (x.State == MarketState.Held && x.HeldUntil < now))),
            // the price is part of the claim: one number has one price for ever, so the price shown is the price paid
            MarketHoldKind.Buy => rows.Where(x => x.SellerAccountId != accountId && x.Price == price && x.VisibleAt <= now &&
                                                  x.EndsAt > now &&
                                                  (x.State == MarketState.Open || (x.State == MarketState.Held && x.HeldUntil < now))),
            _ => rows.Where(x => x.OwnerAccountId == accountId && x.State == MarketState.Box &&
                                 (x.HeldBy == null || x.HeldUntil < now)),
        };
        var won = await rows.ExecuteUpdateAsync(s => s
            .SetProperty(x => x.HeldBy, (Guid?)holder).SetProperty(x => x.HeldUntil, (DateTime?)until)
            .SetProperty(x => x.HolderAccountId, (Guid?)accountId)
            .SetProperty(x => x.State, x => x.State == MarketState.Box ? MarketState.Box : MarketState.Held));
        if (won != 1) return null;
        return await db.MarketListings.AsNoTracking().FirstOrDefaultAsync(x => x.Number == number && x.HeldBy == holder);
    }

    public async Task ReleaseAsync(uint number, Guid holder) =>
        await db.MarketListings.Where(x => x.Number == number && x.HeldBy == holder).ExecuteUpdateAsync(s => s
            .SetProperty(x => x.State, x => x.State == MarketState.Held ? MarketState.Open : x.State)
            .SetProperty(x => x.HeldBy, (Guid?)null).SetProperty(x => x.HeldUntil, (DateTime?)null)
            .SetProperty(x => x.HolderAccountId, (Guid?)null));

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

    public async Task<int> OpenHoldsAsync(Guid accountId)
    {
        var now = await NowAsync();
        return await db.MarketListings.CountAsync(x => x.HolderAccountId == accountId && x.HeldBy != null && x.HeldUntil > now);
    }

    public async Task<MarketTake?> TakeAsync(Guid accountId, long yang, int seconds)
    {
        if (yang <= 0) return null;
        var now = await NowAsync();
        await using var transaction = await db.Database.BeginTransactionAsync();
        var took = await db.MarketBalances.Where(x => x.AccountId == accountId && x.Yang >= yang)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.Yang, x => x.Yang - yang).SetProperty(x => x.UpdatedAt, now));
        if (took != 1) return null;
        var take = new MarketTake { Id = Guid.NewGuid(), AccountId = accountId, Yang = yang, EndsAt = now.AddSeconds(seconds) };
        db.MarketTakes.Add(take);
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        db.Entry(take).State = EntityState.Detached;
        return take;
    }

    public async Task<bool> ReturnTakeAsync(Guid takeId) => await GiveBackAsync(takeId, null) > 0;

    public async Task<int> ReturnExpiredTakesAsync(int batch)
    {
        var now = await NowAsync();
        var due = await db.MarketTakes.AsNoTracking().Where(x => x.EndsAt <= now).OrderBy(x => x.EndsAt).Take(batch).Select(x => x.Id).ToListAsync();
        var count = 0;
        foreach (var id in due) count += await GiveBackAsync(id, now) > 0 ? 1 : 0;
        return count;
    }

    /// <summary>Deleting the row is what decides: whoever deletes it (the seal, or this) is the only one that moves the yang</summary>
    private async Task<long> GiveBackAsync(Guid takeId, DateTime? onlyBefore)
    {
        var now = onlyBefore ?? await NowAsync();
        await using var transaction = await db.Database.BeginTransactionAsync();
        var row = await db.MarketTakes.AsNoTracking().Where(x => x.Id == takeId && (onlyBefore == null || x.EndsAt <= now))
            .Select(x => new { x.AccountId, x.Yang }).FirstOrDefaultAsync();
        if (row is null) return 0;
        if (await db.MarketTakes.Where(x => x.Id == takeId).ExecuteDeleteAsync() != 1) return 0;
        var (account, yang) = (row.AccountId, row.Yang);
        var added = await db.MarketBalances.Where(x => x.AccountId == account)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.Yang, x => x.Yang + yang).SetProperty(x => x.UpdatedAt, now));
        if (added == 0)
        {
            db.MarketBalances.Add(new MarketBalance { AccountId = account, Yang = yang, UpdatedAt = now });
            await db.SaveChangesAsync();
        }

        await transaction.CommitAsync();
        return yang;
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
