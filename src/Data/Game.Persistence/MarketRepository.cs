using Microsoft.EntityFrameworkCore;
using Pallasite.API.Game.Types;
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

/// <summary>One sale as its own account sees it: no other account, only the item and the price</summary>
public sealed record OwnSale(DateTime At, uint Vnum, byte Count, long Price, long Fee, bool Bought);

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

    /// <summary>The prices of those holds together (the yang of the day counts them; a hold to withdraw counts too, which is the safe side)</summary>
    Task<long> OpenHoldYangAsync(Guid accountId);

    /// <summary>Listings the account made since <paramref name="since"/> (for the count of the window)</summary>
    Task<int> ListedSinceAsync(Guid accountId, DateTime since);

    /// <summary>One listing by its number, as it is now (no hold): for the quote</summary>
    Task<MarketListing?> FindAsync(uint number);

    /// <summary>Every listing on sale (open or held, not ended): the source of the search copy</summary>
    Task<IReadOnlyList<MarketListing>> OnSaleAsync(int max);

    /// <summary>
    /// The sales of the last days of ONE account, as that account saw them: the query is selected by the account given by the
    /// connection, never by a number the client sent, and the other account is not in the projection.
    /// </summary>
    Task<IReadOnlyList<OwnSale>> OwnSalesAsync(Guid accountId, DateTime since, int take);

    /// <summary>What the account bought and sold in the market since <paramref name="since"/>, from the sales table (the cache is only faster), and its last purchase</summary>
    Task<(int Purchases, long Yang, DateTime? LastPurchase)> SalesSinceAsync(Guid accountId, DateTime since);

    /// <summary>The usual price of one unit of an item (the median of its last sales), or null with fewer than <paramref name="minSales"/> sales</summary>
    Task<long?> UsualPriceAsync(uint vnum, int minSales);

    /// <summary>The usual price of many items in one query: the median of the sales of the last 30 days (the last 21 of each); items with fewer than <paramref name="minSales"/> are left out</summary>
    Task<IReadOnlyDictionary<uint, long>> UsualPricesAsync(IReadOnlyCollection<uint> vnums, int minSales);

    /// <summary>How many sales the two accounts made between them since <paramref name="since"/>, in either direction</summary>
    Task<int> SalesBetweenAsync(Guid first, Guid second, DateTime since);

    /// <summary>For the staff: the accounts that traded most with this one since <paramref name="since"/> (count and yang), most first</summary>
    Task<IReadOnlyList<(Guid Other, int Count, long Yang)>> PairsAsync(Guid accountId, DateTime since, int top);

    /// <summary>For the staff: holds (or lets go) the balance of the account; false when it has no balance row</summary>
    Task<bool> FreezeAsync(Guid accountId, bool frozen, Guid by = default, string reason = "");

    /// <summary>Who holds the balance, since when and why (null when it is not held)</summary>
    Task<(Guid By, DateTime At, string Reason)?> HoldOfAsync(Guid accountId);

    /// <summary>The balance and whether the staff holds it</summary>
    Task<(long Yang, bool Frozen)> BalanceInfoAsync(Guid accountId);

    /// <summary>Marks the rows of the box that were not announced, and says how many; the yang waiting is read with it</summary>
    Task<(int NewThings, long Yang)> AnnounceBoxAsync(Guid accountId);

    /// <summary>Deletes sales older than <paramref name="before"/>, in a small batch; how many went</summary>
    Task<int> DeleteOldSalesAsync(DateTime before, int batch);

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

    /// <summary>Ends now the open listings of these items (the server bound them to their owners): <see cref="EndExpiredAsync"/> then returns them to the box, as any end</summary>
    Task<int> EndNowAsync(IReadOnlyCollection<uint> vnums);

    /// <summary>The items that lie on sale now, each once</summary>
    Task<IReadOnlyList<uint>> OpenVnumsAsync();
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

    /// <summary>
    /// Each statement is tried again by itself when the database rolls it back (a deadlock, a lock that ran out: <see cref="TransientFailures"/>). The update
    /// is never tried again after it won: a second try would find the listing held by this very claim.
    /// </summary>
    public async Task<MarketListing?> TryHoldAsync(uint number, Guid holder, MarketHoldKind kind, Guid accountId, int holdSeconds, long price = 0)
    {
        var now = await NowAsync();
        var until = now.AddSeconds(holdSeconds);
        // An account whose balance the staff holds claims nothing (listing rows, box rows). The balance is read by a statement of its own, before
        // and after the claim, never inside the UPDATE: a subquery in an UPDATE takes shared locks on MySQL (the gap of the balances table too), and the
        // unit of a sale that inserts the first balance row of an account waited for them while the claim waited for the listing row (a deadlock)
        if (await TransientFailures.RetryAsync(() => FrozenAsync(accountId))) return null;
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
        var won = await TransientFailures.RetryAsync(() => rows.ExecuteUpdateAsync(s => s
            .SetProperty(x => x.HeldBy, (Guid?)holder).SetProperty(x => x.HeldUntil, (DateTime?)until)
            .SetProperty(x => x.HolderAccountId, (Guid?)accountId)
            .SetProperty(x => x.State, x => x.State == MarketState.Box ? MarketState.Box : MarketState.Held)));
        if (won != 1) return null;
        try
        {
            if (await TransientFailures.RetryAsync(() => FrozenAsync(accountId)))
            {
                await ReleaseAsync(number, holder); // held while the staff put the hold on the account: the claim does not stand
                return null;
            }

            return await TransientFailures.RetryAsync(() => db.MarketListings.AsNoTracking().FirstOrDefaultAsync(x => x.Number == number && x.HeldBy == holder));
        }
        catch
        {
            // the claim won and cannot be confirmed: let go of it now, not when the hold runs out (best effort: the end of the hold frees it anyway)
            try
            {
                await ReleaseAsync(number, holder);
            }
            catch (Exception e) when (TransientFailures.IsTransient(e))
            {
                // the hold ends by itself
            }

            throw;
        }
    }

    private Task<bool> FrozenAsync(Guid accountId) => db.MarketBalances.AsNoTracking().AnyAsync(b => b.AccountId == accountId && b.Frozen);

    public Task ReleaseAsync(uint number, Guid holder) =>
        TransientFailures.RetryAsync(() => db.MarketListings.Where(x => x.Number == number && x.HeldBy == holder).ExecuteUpdateAsync(s => s
            .SetProperty(x => x.State, x => x.State == MarketState.Held ? MarketState.Open : x.State)
            .SetProperty(x => x.HeldBy, (Guid?)null).SetProperty(x => x.HeldUntil, (DateTime?)null)
            .SetProperty(x => x.HolderAccountId, (Guid?)null)));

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

    public async Task<MarketListing?> FindAsync(uint number) =>
        await db.MarketListings.AsNoTracking().FirstOrDefaultAsync(x => x.Number == number);

    public async Task<IReadOnlyList<MarketListing>> OnSaleAsync(int max)
    {
        var now = await NowAsync();
        var rows = await (from l in db.MarketListings.AsNoTracking().Where(x => x.State != MarketState.Box && x.EndsAt > now).OrderByDescending(x => x.Number).Take(max)
                          from p in db.Players.AsNoTracking().Where(p => p.Id == l.SellerPlayerId).DefaultIfEmpty()
                          select new { Listing = l, Empire = p == null ? (EEmpire?)null : p.Empire }).ToListAsync();
        foreach (var row in rows) row.Listing.SellerEmpire = row.Empire;
        return rows.Select(x => x.Listing).ToList();
    }

    public async Task<IReadOnlyList<OwnSale>> OwnSalesAsync(Guid accountId, DateTime since, int take)
    {
        await writeBehind.FlushAsync();
        return await db.MarketSales.AsNoTracking()
            .Where(x => x.At >= since && (x.BuyerAccountId == accountId || x.SellerAccountId == accountId))
            .OrderByDescending(x => x.At).Take(take)
            .Select(x => new OwnSale(x.At, x.Vnum, x.Count, x.Price, x.Fee, x.BuyerAccountId == accountId)).ToListAsync();
    }

    public async Task<int> ListedSinceAsync(Guid accountId, DateTime since) =>
        await db.MarketListings.CountAsync(x => x.SellerAccountId == accountId && x.CreatedAt >= since);

    public async Task<int> OpenHoldsAsync(Guid accountId)
    {
        var now = await NowAsync();
        return await db.MarketListings.CountAsync(x => x.HolderAccountId == accountId && x.HeldBy != null && x.HeldUntil > now);
    }

    public async Task<long> OpenHoldYangAsync(Guid accountId)
    {
        var now = await NowAsync();
        var prices = await db.MarketListings.AsNoTracking().Where(x => x.HolderAccountId == accountId && x.HeldBy != null && x.HeldUntil > now)
            .Select(x => x.Price).ToListAsync();
        long sum = 0;
        foreach (var price in prices) sum += price;
        return sum;
    }

    public async Task<(int Purchases, long Yang, DateTime? LastPurchase)> SalesSinceAsync(Guid accountId, DateTime since)
    {
        await writeBehind.FlushAsync();
        var rows = await db.MarketSales.AsNoTracking().Where(x => x.At >= since && (x.BuyerAccountId == accountId || x.SellerAccountId == accountId) &&
                                                                     x.Source == MarketSaleSource.Market)
            .Select(x => new { x.At, x.Price, Bought = x.BuyerAccountId == accountId }).ToListAsync();
        long yang = 0;
        foreach (var row in rows) yang += row.Price; // 64 bits: a sum of prices of up to 1,999,999,999 passes 32
        DateTime? last = null;
        var purchases = 0;
        foreach (var row in rows.Where(x => x.Bought))
        {
            purchases++;
            if (last is null || row.At > last) last = row.At;
        }

        return (purchases, yang, last);
    }

    public async Task<long?> UsualPriceAsync(uint vnum, int minSales)
    {
        var rows = await db.MarketSales.AsNoTracking().Where(x => x.Vnum == vnum && x.Source == MarketSaleSource.Market)
            .OrderByDescending(x => x.At).Take(21).Select(x => new { x.Price, x.Count }).ToListAsync();
        if (rows.Count < minSales) return null;
        var units = rows.Select(x => x.Price / Math.Max(1, (int)x.Count)).Order().ToList();
        return units[units.Count / 2];
    }

    public async Task<IReadOnlyDictionary<uint, long>> UsualPricesAsync(IReadOnlyCollection<uint> vnums, int minSales)
    {
        ArgumentNullException.ThrowIfNull(vnums);
        if (vnums.Count == 0) return new Dictionary<uint, long>();
        var since = (await NowAsync()).AddDays(-30);
        var rows = await db.MarketSales.AsNoTracking().Where(x => vnums.Contains(x.Vnum) && x.Source == MarketSaleSource.Market && x.At >= since)
            .OrderByDescending(x => x.At).Take(20_000).Select(x => new { x.Vnum, x.Price, x.Count }).ToListAsync();
        var result = new Dictionary<uint, long>();
        foreach (var group in rows.GroupBy(x => x.Vnum))
        {
            var units = group.Take(21).Select(x => (long)(x.Price / Math.Max(1, (int)x.Count))).Order().ToList();
            if (units.Count >= minSales) result[group.Key] = units[units.Count / 2];
        }

        return result;
    }

    public async Task<IReadOnlyList<(Guid Other, int Count, long Yang)>> PairsAsync(Guid accountId, DateTime since, int top)
    {
        var rows = await db.MarketSales.AsNoTracking().Where(x => x.At >= since && (x.BuyerAccountId == accountId || x.SellerAccountId == accountId))
            .GroupBy(x => x.BuyerAccountId == accountId ? x.SellerAccountId : x.BuyerAccountId)
            .Select(g => new { Other = g.Key, Count = g.Count(), Yang = g.Sum(x => (long)x.Price) })
            .OrderByDescending(x => x.Count).ThenBy(x => x.Other).Take(top).ToListAsync();
        return rows.Select(x => (x.Other, x.Count, x.Yang)).ToList();
    }

    public async Task<(Guid By, DateTime At, string Reason)?> HoldOfAsync(Guid accountId)
    {
        var row = await db.MarketBalances.AsNoTracking().Where(x => x.AccountId == accountId && x.Frozen).Select(x => new { x.HeldBy, x.HeldAt, x.HeldReason })
            .SingleOrDefaultAsync();
        return row is null ? null : (row.HeldBy ?? Guid.Empty, row.HeldAt ?? default, row.HeldReason ?? "");
    }

    public async Task<bool> FreezeAsync(Guid accountId, bool frozen, Guid by = default, string reason = "")
    {
        var at = frozen ? await NowAsync() : (DateTime?)null;
        Guid? who = frozen ? by : null;
        var why = frozen ? reason : null;

        // a hold only takes a balance that is not held, in the update itself: two staff at the same moment, one wins and the other is told it is held
        if (await db.MarketBalances.Where(x => x.AccountId == accountId && (!frozen || !x.Frozen)).ExecuteUpdateAsync(s => s.SetProperty(x => x.Frozen, frozen)
                .SetProperty(x => x.HeldBy, who).SetProperty(x => x.HeldAt, at).SetProperty(x => x.HeldReason, why)) == 1) return true;
        if (!frozen || await db.MarketBalances.AnyAsync(x => x.AccountId == accountId)) return false; // no row to let go, or already held

        // a hold makes the row when there is none: a suspect with an empty box can still be stopped from listing and buying
        db.MarketBalances.Add(new MarketBalance { AccountId = accountId, Yang = 0, UpdatedAt = at!.Value, Frozen = true, HeldBy = by, HeldAt = at, HeldReason = reason });
        try
        {
            await db.SaveChangesAsync();
            return true;
        }
        catch (DbUpdateException)
        {
            db.ChangeTracker.Clear(); // the row was made in the meantime: try once more as an update (held by someone else: false)
            return await FreezeAsync(accountId, frozen, by, reason);
        }
    }

    public async Task<(long Yang, bool Frozen)> BalanceInfoAsync(Guid accountId)
    {
        var row = await db.MarketBalances.AsNoTracking().Where(x => x.AccountId == accountId).Select(x => new { x.Yang, x.Frozen }).SingleOrDefaultAsync();
        return row is null ? (0, false) : (row.Yang, row.Frozen);
    }

    public async Task<int> SalesBetweenAsync(Guid first, Guid second, DateTime since) =>
        await db.MarketSales.CountAsync(x => x.At >= since &&
            ((x.BuyerAccountId == first && x.SellerAccountId == second) || (x.BuyerAccountId == second && x.SellerAccountId == first)));

    public async Task<(int NewThings, long Yang)> AnnounceBoxAsync(Guid accountId)
    {
        await writeBehind.FlushAsync();
        var news = await db.MarketListings.Where(x => x.OwnerAccountId == accountId && x.State == MarketState.Box && !x.Announced)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.Announced, true));
        var yang = await db.MarketBalances.AsNoTracking().Where(x => x.AccountId == accountId).Select(x => x.Yang).FirstOrDefaultAsync();
        return (news, yang);
    }

    public async Task<int> DeleteOldSalesAsync(DateTime before, int batch)
    {
        var ids = await db.MarketSales.AsNoTracking().Where(x => x.At < before).OrderBy(x => x.Id).Take(batch).Select(x => x.Id).ToListAsync();
        if (ids.Count == 0) return 0;
        return await db.MarketSales.Where(x => ids.Contains(x.Id)).ExecuteDeleteAsync();
    }

    public async Task<MarketTake?> TakeAsync(Guid accountId, long yang, int seconds)
    {
        if (yang <= 0) return null;
        var now = await NowAsync();
        await using var transaction = await db.Database.BeginTransactionAsync();
        var took = await db.MarketBalances.Where(x => x.AccountId == accountId && !x.Frozen && x.Yang >= yang)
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

    public async Task<IReadOnlyList<uint>> OpenVnumsAsync() => await db.MarketListings.AsNoTracking().Where(x => x.State == MarketState.Open).Select(x => x.Vnum).Distinct().ToListAsync();

    public async Task<int> EndNowAsync(IReadOnlyCollection<uint> vnums)
    {
        var now = await NowAsync();
        var list = vnums.ToArray();
        return await db.MarketListings.Where(x => x.State == MarketState.Open && x.EndsAt > now && list.Contains(x.Vnum))
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.EndsAt, now));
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
