using Pallasite.Game.Persistence;
using Pallasite.Game.Persistence.Entities;

namespace Pallasite.Game.Market;

/// <summary>
/// The market's database on the thread pool. A request starts on the tick, and what a provider does before its first wait (the connection, the
/// query, and with SQLite all of it) and after it (rows into objects, the change tracking) would run there, whatever the database; so each call runs
/// whole on the pool and only the awaiting caller comes back to the tick. The service keeps its checks on the tick between the calls; the context is used by one call at a time.
/// </summary>
internal sealed class PooledMarketRepository(IMarketRepository inner) : IMarketRepository
{
    public Task<DateTime> NowAsync() => Task.Run(() => inner.NowAsync());

    public Task<MarketListing?> TryHoldAsync(uint number, Guid holder, MarketHoldKind kind, Guid accountId, int holdSeconds, long price = 0) => Task.Run(() => inner.TryHoldAsync(number, holder, kind, accountId, holdSeconds, price));

    public Task ReleaseAsync(uint number, Guid holder) => Task.Run(() => inner.ReleaseAsync(number, holder));

    public Task<IReadOnlyList<MarketListing>> SellingAsync(Guid accountId) => Task.Run(() => inner.SellingAsync(accountId));

    public Task<IReadOnlyList<MarketListing>> BoxAsync(Guid accountId) => Task.Run(() => inner.BoxAsync(accountId));

    public Task<(int Listings, int Things)> CountAsync(Guid accountId) => Task.Run(() => inner.CountAsync(accountId));

    public Task<uint?> NumberOfAsync(Guid itemId) => Task.Run(() => inner.NumberOfAsync(itemId));

    public Task<int> OpenHoldsAsync(Guid accountId) => Task.Run(() => inner.OpenHoldsAsync(accountId));

    public Task<long> OpenHoldYangAsync(Guid accountId) => Task.Run(() => inner.OpenHoldYangAsync(accountId));

    public Task<int> ListedSinceAsync(Guid accountId, DateTime since) => Task.Run(() => inner.ListedSinceAsync(accountId, since));

    public Task<MarketListing?> FindAsync(uint number) => Task.Run(() => inner.FindAsync(number));

    public Task<IReadOnlyList<MarketListing>> OnSaleAsync(int max) => Task.Run(() => inner.OnSaleAsync(max));

    public Task OnSaleNumbersAsync(int max, ICollection<uint> into) => Task.Run(() => inner.OnSaleNumbersAsync(max, into));

    public Task<IReadOnlyList<MarketListing>> OnSaleByNumberAsync(IReadOnlyCollection<uint> numbers) => Task.Run(() => inner.OnSaleByNumberAsync(numbers));

    public Task<IReadOnlyList<OwnSale>> OwnSalesAsync(Guid accountId, DateTime since, int take) => Task.Run(() => inner.OwnSalesAsync(accountId, since, take));

    public Task<(int Purchases, long Yang, DateTime? LastPurchase)> SalesSinceAsync(Guid accountId, DateTime since) => Task.Run(() => inner.SalesSinceAsync(accountId, since));

    public Task<long?> UsualPriceAsync(uint vnum, int minSales) => Task.Run(() => inner.UsualPriceAsync(vnum, minSales));

    public Task<IReadOnlyDictionary<uint, long>> UsualPricesAsync(IReadOnlyCollection<uint> vnums, int minSales) => Task.Run(() => inner.UsualPricesAsync(vnums, minSales));

    public Task<int> SalesBetweenAsync(Guid first, Guid second, DateTime since) => Task.Run(() => inner.SalesBetweenAsync(first, second, since));

    public Task<IReadOnlyList<(Guid Other, int Count, long Yang)>> PairsAsync(Guid accountId, DateTime since, int top) => Task.Run(() => inner.PairsAsync(accountId, since, top));

    public Task<bool> FreezeAsync(Guid accountId, bool frozen, Guid by = default, string reason = "") => Task.Run(() => inner.FreezeAsync(accountId, frozen, by, reason));

    public Task<(Guid By, DateTime At, string Reason)?> HoldOfAsync(Guid accountId) => Task.Run(() => inner.HoldOfAsync(accountId));

    public Task<(long Yang, bool Frozen)> BalanceInfoAsync(Guid accountId) => Task.Run(() => inner.BalanceInfoAsync(accountId));

    public Task<(int NewThings, long Yang)> AnnounceBoxAsync(Guid accountId) => Task.Run(() => inner.AnnounceBoxAsync(accountId));

    public Task<int> DeleteOldSalesAsync(DateTime before, int batch) => Task.Run(() => inner.DeleteOldSalesAsync(before, batch));

    public Task<MarketTake?> TakeAsync(Guid accountId, long yang, int seconds) => Task.Run(() => inner.TakeAsync(accountId, yang, seconds));

    public Task<bool> ReturnTakeAsync(Guid takeId) => Task.Run(() => inner.ReturnTakeAsync(takeId));

    public Task<int> ReturnExpiredTakesAsync(int batch) => Task.Run(() => inner.ReturnExpiredTakesAsync(batch));

    public Task<long> BalanceAsync(Guid accountId) => Task.Run(() => inner.BalanceAsync(accountId));

    public Task<IReadOnlyList<MarketEnded>> EndExpiredAsync(int batch) => Task.Run(() => inner.EndExpiredAsync(batch));
}
