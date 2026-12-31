using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API.Core.Models;
using Pallasite.Game.Persistence.Entities;

namespace Pallasite.Game.Persistence;

/// <summary>
/// The writes of the player market (docs/design/economy/player-market.md): a listing is inserted, sealed (deleted, or sent to a box) only if
/// it is still held by the one who asks, and a balance is added to. The hold itself is taken outside this queue (<see cref="MarketRepository"/>).
/// </summary>
public sealed partial class WriteBehindQueue
{
    /// <summary>The pseudo owner of an item that sits in the market, in the movement log (the storage has <see cref="StorageOwner"/>)</summary>
    public const uint MarketOwner = uint.MaxValue - 1;

    /// <summary>What a sealed listing becomes: deleted (the item goes to a bag, or was sold), or a row of somebody's box</summary>
    public enum MarketSeal : byte
    {
        Delete = 0,
        Box = 1,
    }

    private sealed record MarketInsertOp(uint PlayerId, MarketListing Row, PlayerSession? Session, MoveTag? Tag);

    private sealed record MarketSealOp(uint PlayerId, uint Number, Guid Holder, Guid ItemId, uint Vnum, byte Count,
        MarketSeal Seal, Guid OwnerAccountId, MarketBoxReason Reason, PlayerSession? Session, MoveTag? Tag);

    private sealed record MarketBalanceOp(uint PlayerId, Guid AccountId, long Yang, PlayerSession? Session);

    private sealed record MarketSaleOp(uint PlayerId, MarketSale Row, PlayerSession? Session);

    /// <summary>The hold a unit needs to find as it was (see <see cref="ExpectMarketHold"/>)</summary>
    private readonly record struct MarketHold(uint Number, Guid Holder);

    /// <summary>Yang the unit takes from a balance: the unit is refused if the balance has less</summary>
    private readonly record struct MarketTake(Guid Id);

    /// <summary>
    /// Queues a new listing (its <c>Number</c> is given by the database, and is read back by the item id once the unit is
    /// committed). The row must carry the item's columns; the caller deletes the item's row in the bag in the same unit.
    /// </summary>
    public void InsertMarketListing(uint playerId, MarketListing row, PlayerSession? session)
    {
        ArgumentNullException.ThrowIfNull(row);
        Enqueue(new Op(default, null, null, null, null, new MarketInsertOp(playerId, row, WriterOf(playerId, session),
            MoveScope.Current)));
    }

    /// <summary>
    /// Ends a listing that <paramref name="holder"/> holds: deletes it, or turns it into a row of the box of
    /// <paramref name="ownerAccountId"/>. Pair it with <see cref="ExpectMarketHold"/> in the same unit: this changes no row
    /// if somebody else holds the listing, and the expectation is what refuses the unit.
    /// </summary>
    public void SealMarketListing(uint playerId, MarketListing listing, Guid holder, MarketSeal seal,
        PlayerSession? session, Guid ownerAccountId = default, MarketBoxReason reason = MarketBoxReason.None)
    {
        ArgumentNullException.ThrowIfNull(listing);
        Enqueue(new Op(default, null, null, null, null, new MarketSealOp(playerId, listing.Number, holder, listing.ItemId,
            listing.Vnum, listing.Count, seal, ownerAccountId, reason, WriterOf(playerId, session), MoveScope.Current)));
    }

    /// <summary>The unit is refused whole, with a <see cref="StorageConflictException"/>, if the listing is no longer held by <paramref name="holder"/></summary>
    public void ExpectMarketHold(uint playerId, uint number, Guid holder, PlayerSession? session) =>
        Enqueue(new Op(default, null, null, null, null, new StorageExpectOp(playerId, default, [], [], [], [],
            WriterOf(playerId, session), new MarketHold(number, holder))));

    /// <summary>
    /// The unit is refused whole, with a <see cref="StorageConflictException"/>, if the character is marked for a new name in the database
    /// already (the staff can mark it from another process); else this marks it
    /// </summary>
    public void ExpectNoNameMark(uint playerId, PlayerSession? session) =>
        Enqueue(new Op(default, null, null, null, null, new StorageExpectOp(playerId, default, [], [], [], [],
            WriterOf(playerId, session), NameMark: true)));

    /// <summary>Adds yang to the box of an account (never written whole: two processes add to the same number)</summary>
    public void AddMarketBalance(uint playerId, Guid accountId, long yang, PlayerSession? session)
    {
        if (yang <= 0) throw new ArgumentOutOfRangeException(nameof(yang));
        Enqueue(new Op(default, null, null, null, null, new MarketBalanceOp(playerId, accountId, yang,
            WriterOf(playerId, session))));
    }

    /// <summary>
    /// The seal of a collection: the unit deletes the take <paramref name="takeId"/> (the delete is the check) and is refused whole,
    /// with a <see cref="StorageConflictException"/>, if the take already went back to the balance.
    /// </summary>
    public void SealMarketTake(uint playerId, Guid takeId, PlayerSession? session) =>
        Enqueue(new Op(default, null, null, null, null, new StorageExpectOp(playerId, default, [], [], [], [],
            WriterOf(playerId, session), null, new MarketTake(takeId))));

    /// <summary>The row of a sale (see <see cref="MarketSale"/>), written in the unit that moves the item and the yang</summary>
    public void RecordMarketSale(uint playerId, MarketSale sale, PlayerSession? session)
    {
        ArgumentNullException.ThrowIfNull(sale);
        Enqueue(new Op(default, null, null, null, null, new MarketSaleOp(playerId, sale, WriterOf(playerId, session))));
    }

    private static async Task<bool> MarketTakeHoldsAsync(GameDbContext db, MarketTake take, CancellationToken token)
    {
        var id = take.Id;
        return await db.MarketTakes.Where(x => x.Id == id).ExecuteDeleteAsync(token) == 1;
    }

    private TimeProvider? _marketClock;

    /// <summary>The time provider of the host (the one the repository uses), taken once</summary>
    private TimeProvider MarketClock()
    {
        if (_marketClock is { } known) return known;
        using var scope = _scopeFactory.CreateScope();
        return _marketClock = scope.ServiceProvider.GetService<TimeProvider>() ?? TimeProvider.System;
    }

    private async Task<bool> MarketHoldsAsync(GameDbContext db, MarketHold hold, CancellationToken token)
    {
        var (number, holder) = (hold.Number, hold.Holder);
        // the hold must still be alive by the clock of the database: a seal that lands after its hold ended is refused (the row may have
        // been taken by somebody else, or the erasure of the buyer may have run)
        var now = await MarketRepository.NowOfAsync(db, MarketClock());
        var touched = await db.MarketListings.Where(x => x.Number == number && x.HeldBy == holder && x.HeldUntil > now)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.HeldBy, x => x.HeldBy), token);
        return touched == 1;
    }

    /// <summary>The market ids of a batch, as they are now: the movement log's start for them</summary>
    private async Task LoadPriorMarketAsync(GameDbContext db, CancellationToken token)
    {
        if (_changes.MarketSeq.Count == 0) return;
        var ids = _changes.MarketSeq.OfType<MarketSealOp>().Select(x => x.ItemId).ToList();
        if (ids.Count == 0) return;
        await foreach (var row in db.MarketListings.Where(x => ids.Contains(x.ItemId))
                           .Select(x => new { x.ItemId, x.Vnum, x.Count }).AsAsyncEnumerable().WithCancellation(token))
        {
            _priorStorage[row.ItemId] = new PriorItem(MarketOwner, row.Vnum, row.Count);
        }
    }

    /// <summary>In the order the unit queued them: a withdrawn item may be listed again in the same batch</summary>
    private static async Task WriteMarketAsync(GameDbContext db, Changes changes, CancellationToken token)
    {
        var now = DateTime.UtcNow;
        foreach (var step in changes.MarketSeq)
        {
            switch (step)
            {
                case MarketInsertOp insert:
                    insert.Row.CreatedAt = now;
                    db.MarketListings.Add(insert.Row);
                    await db.SaveChangesAsync(token); // the next step may seal it: the row has to be there
                    db.Entry(insert.Row).State = EntityState.Detached;
                    break;
                case MarketSealOp seal:
                    var (number, holder, owner, reason) = (seal.Number, seal.Holder, seal.OwnerAccountId, seal.Reason);
                    if (seal.Seal == MarketSeal.Delete)
                    {
                        await db.MarketListings.Where(x => x.Number == number && x.HeldBy == holder).ExecuteDeleteAsync(token);
                    }
                    else
                    {
                        await db.MarketListings.Where(x => x.Number == number && x.HeldBy == holder).ExecuteUpdateAsync(s => s
                            .SetProperty(x => x.State, MarketState.Box).SetProperty(x => x.OwnerAccountId, owner)
                            .SetProperty(x => x.BoxReason, reason).SetProperty(x => x.HeldBy, (Guid?)null)
                            .SetProperty(x => x.HeldUntil, (DateTime?)null)
                            .SetProperty(x => x.HolderAccountId, (Guid?)null), token);
                    }

                    break;
                case MarketSaleOp sale:
                    sale.Row.At = now;
                    db.MarketSales.Add(sale.Row);
                    await db.SaveChangesAsync(token);
                    db.Entry(sale.Row).State = EntityState.Detached;
                    break;
                case MarketBalanceOp balance:
                    var (account, yang) = (balance.AccountId, balance.Yang);
                    var added = await db.MarketBalances.Where(x => x.AccountId == account).ExecuteUpdateAsync(s => s
                        .SetProperty(x => x.Yang, x => x.Yang + yang).SetProperty(x => x.UpdatedAt, now), token);
                    if (added == 0)
                    {
                        // ponytail: two processes adding the very first row of an account at once: the second gets a key error and its batch is retried
                        db.MarketBalances.Add(new MarketBalance { AccountId = account, Yang = yang, UpdatedAt = now });
                        await db.SaveChangesAsync(token);
                    }

                    break;
            }
        }
    }
}
