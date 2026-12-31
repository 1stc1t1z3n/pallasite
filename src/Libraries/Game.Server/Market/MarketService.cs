using System.Collections.Concurrent;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Extensions;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Game.Types.Monsters;
using Pallasite.API.Game.World;
using Pallasite.API.Packets.Market;
using Pallasite.Game.Extensions;
using Pallasite.Game.Persistence;
using Pallasite.Game.Persistence.Entities;
using Pallasite.Game.PlayerUtils;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.Market;

/// <summary>
/// The player market, listing and taking back (docs/design/economy/player-market.md, ME2). Every flow checks on the tick, waits for the database
/// with <c>BeginCommitUnit</c> and changes memory and client only after the database has answered. A listing is claimed with a hold (one
/// conditional update, off the tick, outside the write queue) before anything is changed.
/// ponytail: a committed unit waits for the batch of the whole write queue, not only for its own rows; one request waits as long as the
/// queue is long. Fine while the queue is short; a commit of its own for the market is the upgrade if the market's requests wait too long.
/// </summary>
internal sealed class MarketService(IOptions<GameOptions> options, IItemManager items, IWorld world, TimeProvider time,
    MarketIndex index, ILogger<MarketService> logger, ICommandManager? commands = null, SimulationThread? simulation = null, ICacheManager? cacheManager = null) : IDisposable
{
    public void Dispose()
    {
        _searching.Dispose();
        _asking.Dispose();
    }

    private MarketOptions Settings => options.Value.Market;

    /// <summary>Most box rows one <c>/market_collect</c> takes: each is a unit of its own</summary>
    internal const int CollectBatch = 20;

    /// <summary>
    /// The one question for acting (listing, withdrawing, buying, collecting): why not now, or null. It is asked when the request arrives
    /// and again on the tick after the hold, because the world moved during the wait. Looking (searching) asks a shorter one.
    /// </summary>
    internal Text? WhyNot(PlayerEntity p, bool inFlight = false)
    {
        // the shared list (dead, leaving, windows, a write in flight); the market adds the duel and the fight. After the hold the market's own request is
        // in flight (inFlight), which alone is no reason.
        if (p.IsGone) return Texts.Market.Window; // the shared list does not look at a disposed player
        var shared = p.WhyNot(Activity.Market, inFlight);
        if (shared is { Reason: Reason.Dead or Reason.Gone }) return TextOf(shared.Value);
        if (p.InDuel) return Texts.Market.Duel;
        if (p.MsSinceLastHit < Settings.FightSeconds * 1000L) return Texts.Market.Fight;
        return shared is { } why ? TextOf(why) : null;
    }

    private static Text TextOf(Refusal why) => why.Reason switch
    {
        Reason.Dead => Texts.Market.Dead,
        Reason.MarketBusy or Reason.YangBusy or Reason.Pending => Texts.Market.Busy,
        _ => Texts.Market.Window,
    };

    /// <summary>On true, <paramref name="scope"/> belongs to the caller (one scope per request, see <c>CreateMarketScope</c>)</summary>
    private bool Gate(PlayerEntity p, out IMarketRepository repo, out Guid account, out IServiceScope? scope, bool paced = true)
    {
        (repo, account, scope) = (null!, default, null);
        if (p.RefuseInQuiz()) return false; // the packets and the chat commands alike

        var o = Settings;
        if (!o.Enabled || p.WriteBehind is null || p.Connection.AccountId is not { } id)
        {
            Say(p, Texts.Market.Closed);
            return false;
        }

        if (p.Player.Level < o.MinLevel) Say(p, Texts.Market.Level, o.MinLevel);
        else if (WhyNot(p) is { } why) Say(p, why);
        else if (paced && !AttemptPaced(p, o)) Say(p, Texts.Market.Slow); // looking at the box or the sales does not count, acting does
        else
        {
            scope = p.CreateMarketScope();
            (repo, account) = (scope.ServiceProvider.GetRequiredService<IMarketRepository>(), id);
            return true;
        }

        return false;
    }

    /// <summary>One attempt each <see cref="MarketOptions.AttemptWaitMilliseconds"/> per player, in memory: an attempt that fails still costs reads and the queue</summary>
    private bool AttemptPaced(PlayerEntity p, MarketOptions o)
    {
        var now = time.GetTimestamp();
        if (p.MarketLastAttempt != 0 && time.GetElapsedTime(p.MarketLastAttempt, now).TotalMilliseconds < o.AttemptWaitMilliseconds) return false;
        p.MarketLastAttempt = now;
        return true;
    }

    /// <summary>A balance the staff holds stops everything of the account in the market; what is in the box waits, nothing is lost. The player is told the market is closed for a moment.</summary>
    private static async Task<bool> HeldAsync(PlayerEntity p, IMarketRepository repo, Guid account)
    {
        if (!(await repo.BalanceInfoAsync(account)).Frozen) return false;
        p.SendText(Texts.Market.Closed);
        return true;
    }

    /// <summary>Whether the seller is under a ban or a suspension; null when the sanctions service failed or did not answer in time (logged)</summary>
    private async Task<bool?> SellerBlockedAsync(Func<IServiceScope> scopes, Guid seller)
    {
        try
        {
            var blocked = await AskSanctionsAsync(scopes, [seller]).WaitAsync(TimeSpan.FromSeconds(Math.Max(1, Settings.SanctionWaitSeconds)));
            return blocked.Count > 0;
        }
        catch (Exception e) when (e is not OperationCanceledException || e is TaskCanceledException)
        {
            logger.LogError(e, "The sanctions service did not answer for market seller {Seller}; the purchase is refused for now", seller);
            return null;
        }
    }

    /// <summary>Test hook of this service: called on the thread that starts each sanctions call</summary>
    internal Action? SanctionsProbe { get; set; }

    /// <summary>
    /// The call runs on the pool with a scope of its own that lives until the call ends, also when the caller gave up waiting
    /// (the caller's scope may be disposed by then).
    /// </summary>
    private Task<IReadOnlyList<Guid>> AskSanctionsAsync(Func<IServiceScope> scopes, IReadOnlyCollection<Guid> ask) => Task.Run(async () =>
    {
        SanctionsProbe?.Invoke();
        using var own = scopes();
        return await own.ServiceProvider.GetRequiredService<ISanctionService>().BlockedAmongAsync(ask);
    });

    private readonly ConcurrentDictionary<Guid, (bool Blocked, long At)> _sanctioned = new();
    private static readonly TimeSpan SanctionKept = TimeSpan.FromSeconds(45);
    private const int MaxSanctionsKept = 20_000;

    /// <summary>
    /// Which of these accounts are under a ban or a suspension, from the answers kept for 45 seconds (the search and the quote use the same ones, so the
    /// listing of a banned seller is gone for both). Null when the service did not answer: nothing is shown then.
    /// </summary>
    private async Task<HashSet<Guid>?> BlockedAmongAsync(Func<IServiceScope> scopes, IReadOnlyCollection<Guid> sellers)
    {
        if (StaleSellers(sellers).Count > 0)
        {
            var wait = TimeSpan.FromSeconds(Math.Max(1, Settings.SanctionWaitSeconds));
            try
            {
                if (!await _asking.WaitAsync(wait)) throw new TimeoutException("another search is asking the sanctions service");
                try
                {
                    // one asks at each expiry: the ones that waited find the answers fresh
                    var ask = StaleSellers(sellers);
                    if (ask.Count > 0)
                    {
                        var blocked = (await AskSanctionsAsync(scopes, ask).WaitAsync(wait)).ToHashSet();
                        if (_sanctioned.Count > MaxSanctionsKept) _sanctioned.Clear();
                        var now = time.GetTimestamp();
                        foreach (var x in ask) _sanctioned[x] = (blocked.Contains(x), now);
                    }
                }
                finally
                {
                    _asking.Release();
                }
            }
            catch (Exception e) when (e is not OperationCanceledException || e is TaskCanceledException)
            {
                logger.LogError(e, "The sanctions service did not answer for the market; nothing is shown");
                return null;
            }
        }

        return [.. sellers.Where(x => _sanctioned.TryGetValue(x, out var kept) && kept.Blocked)];
    }

    private readonly SemaphoreSlim _asking = new(1, 1);

    private List<Guid> StaleSellers(IReadOnlyCollection<Guid> sellers)
    {
        var now = time.GetTimestamp();
        return [.. sellers.Where(x => !_sanctioned.TryGetValue(x, out var kept) || time.GetElapsedTime(kept.At, now) > SanctionKept)];
    }

    private string NameOf(uint vnum) => items.GetItem(vnum)?.TranslatedName ?? "?";

    /// <summary>The fee for a price, rounded up (never less than 1 yang for a percent above zero)</summary>
    internal static long FeeOf(long price, int percent) => (price * percent + 99) / 100;

    // ---- selling

    public async Task SellAsync(PlayerEntity p, int cell, long price, int days)
    {
        if (!Gate(p, out var repo, out var account, out var scope)) return;
        using var _ = scope;
        var o = Settings;
        var hours = days switch { 1 => 24, 3 => 72, _ => 0 };
        if (hours == 0 || !o.AllowedHours.Contains(hours))
        {
            Say(p, Texts.Market.Days);
            return;
        }

        if (price < o.MinPrice || price > o.MaxPrice)
        {
            Say(p, Texts.Market.Price, o.MinPrice, o.MaxPrice);
            return;
        }

        if (Sellable(p, cell) is not { } item || ProtoRefuses(p, item))
        {
            Say(p, Texts.Market.Item);
            return;
        }

        // no listing below what the NPC shop pays for the item (its price and nothing more)
        var floor = items.GetItem(item.ItemId) is { } proto ? Math.Max(o.MinPrice, Pallasite.Game.World.Shop.SellPrice(proto, item.Count)) : o.MinPrice;
        if (price < floor)
        {
            p.SendText(Texts.Market.Price, floor, o.MaxPrice);
            return;
        }

        var fee = FeeOf(price, o.ListingFeePercent);
        if (p.Player.Gold < fee)
        {
            Say(p, Texts.Market.NoYang);
            return;
        }

        p.MarketBusy = true;
        p.Bag.Mark(item); // nothing else may use or move it while the database decides
        var yangOpen = false;
        var unknown = false;
        try
        {
            if (!await CheckLimitsAsync(p, repo, account, o)) return;
            var now = await repo.NowAsync();

            // the wait took time: everything again, with no await up to the unit
            if (!ReferenceEquals(p.Inventory.GetItem((ushort)cell), item) || item.Position != cell || p.IsExpired(item) || p.Player.Gold < fee ||
                WhyNot(p, true) is not null)
            {
                Say(p, Texts.Market.Item);
                return;
            }

            var row = MarketListing.Of(item);
            (row.Price, row.ListingFee, row.SellerAccountId, row.SellerPlayerId, row.SellerName) =
                (price, fee, account, p.Player.Id, p.Player.Name);
            (row.VisibleAt, row.EndsAt, row.State) = (now.AddSeconds(o.HiddenSeconds), now.AddHours(hours), MarketState.Open);

            var committing = false;
            p.BeginYang(); // no snapshot of the player is written on its own until the outcome of the unit is known
            yangOpen = true;
            try
            {
                using var move = MoveScope.Begin(MoveReason.MarketListed);
                using var unit = p.BeginCommitUnit();
                using (p.AssemblingYang()) p.AddPoint(EPoint.GOLD, -(int)fee); // the unit's own snapshot
                p.QueueItemDelete(item);
                p.WriteBehind!.InsertMarketListing(p.Player.Id, row, p.Session);
                committing = true;
                await unit.CommitAsync();
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                if (p.KnownNotWritten(e, committing, "market listing", conflictWroteNothing: true))
                {
                    GiveBack(p, account, fee); // nothing was written: the yang is back, at most up to the limit
                    p.SendPoints();
                    Say(p, Texts.Market.Closed);
                    logger.LogWarning(e, "A market listing of {Player} was not written", p.Player.Id);
                }
                else
                {
                    unknown = true;
                }

                return;
            }

            EconomyMeter.Yang(MoveReason.MarketListed, -fee); // the reason only moves things: what leaves the game is told here
            var oldPosition = (ushort)item.Position;
            p.RemoveItem(item);
            p.SendRemoveItem(item.Window, oldPosition);
            item.PlayerId = 0;
            p.SendPoints();
            var name = NameOf(item.ItemId);
            await CountListingAsync(p, account); // only a listing that was written counts for the day
            await WarnLowListingAsync(repo, row, price, account);
            Say(p, Texts.Market.Listed, name, price, hours, fee, price - FeeOf(price, o.SaleFeePercent)); // last: the reply code is made from it
            await p.ForgetCachedItemAsync(item);
        }
        finally
        {
            if (yangOpen) p.EndYang(unknown);
            p.Bag.Unmark(item);
            p.MarketBusy = false;
        }
    }

    private static ItemInstance? Sellable(PlayerEntity p, int cell) =>
        cell >= 0 && cell < p.Inventory.Size && p.Inventory.GetItem((ushort)cell) is { } item && item.Position == cell &&
        item.Window == WindowType.INVENTORY && item.PlayerId == p.Player.Id && item.Count > 0 && !p.IsHeld(item) &&
        item.Id != Guid.Empty && item.Sockets is { Length: ItemInstance.SOCKET_COUNT } &&
        item.Attributes is { Length: ItemInstance.ATTRIBUTE_COUNT }
            ? item
            : null;

    private bool Bound(uint vnum) => items.GetItem(vnum) is { } proto && (proto.AntiFlags & WayOut.Market) != 0;

    /// <summary>Anti flags, and a running clock (a timed item never goes to a market)</summary>
    private bool ProtoRefuses(PlayerEntity p, ItemInstance item)
    {
        if (items.GetItem(item.ItemId) is not { } proto) return true;
        if ((proto.AntiFlags & WayOut.Market) != 0 || item.Bound) return true;
        return proto.Limits.Any(l => (ELimitType)l.Type is ELimitType.REAL_TIME or ELimitType.REAL_TIME_START_FIRST_USE);
    }

    /// <summary>The limits of the account; false, with the text told, when one is reached</summary>
    private async Task<bool> CheckLimitsAsync(PlayerEntity p, IMarketRepository repo, Guid account, MarketOptions o)
    {
        if ((await repo.BalanceInfoAsync(account)).Frozen)
        {
            p.SendText(Texts.Market.Closed);
            return false;
        }

        var (listings, things) = await repo.CountAsync(account);
        if (listings >= o.MaxListings)
        {
            Say(p, Texts.Market.TooMany, o.MaxListings);
            return false;
        }

        if (things >= o.MaxTogether)
        {
            Say(p, Texts.Market.Full, o.MaxTogether);
            return false;
        }

        // a day starts at 06:00; the counter is kept in the cache shared by the cores, and starts again if the cache is lost
        if (p.SharedCache is { } cache)
        {
            // ponytail: read, then counted after the write: two characters of one account listing at the same moment can pass together,
            // so the day can end one or two over the limit. A conditional counter in the database is the upgrade.
            var today = await cache.GetAsync<int>(DayKey(account));
            if (today >= o.MaxListingsPerDay)
            {
                Say(p, Texts.Market.Day);
                return false;
            }
        }

        return true;
    }

    private async Task CountListingAsync(PlayerEntity p, Guid account)
    {
        if (p.SharedCache is not { } cache) return;
        try
        {
            await cache.IncrAsync(DayKey(account), TimeSpan.FromHours(30));
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            logger.LogWarning(e, "The listings of the day of account {Account} were not counted", account);
        }
    }

    private string DayKey(Guid account) =>
        $"market:listed:{account:N}:{(time.GetLocalNow() - TimeSpan.FromHours(6)).Date:yyyyMMdd}";

    // ---- withdrawing

    public async Task WithdrawAsync(PlayerEntity p, uint number)
    {
        if (!Gate(p, out var repo, out var account, out var scope)) return;
        using var _ = scope;
        var o = Settings;
        if (await HeldAsync(p, repo, account)) return;
        p.MarketBusy = true;
        var holder = Guid.NewGuid();
        var sealedByUs = false;
        try
        {
            // the claim: one conditional update. Nothing is changed before its answer.
            var (busy, listing) = await HoldAsync(p, repo, number, holder, MarketHoldKind.Withdraw, account, o.HoldSeconds);
            if (busy) return;
            if (listing is null)
            {
                Say(p, Texts.Market.NotYours);
                return;
            }

            var now = await repo.NowAsync();
            if (WhyNot(p, true) is { } why)
            {
                Say(p, why);
                return;
            }

            var refund = now < listing.VisibleAt ? listing.ListingFee : 0;
            var item = listing.ToItem();
            var placed = ((Inventory)p.Inventory).TryPlaceFirstFree(item);
            var committing = false;
            long given = 0; // the yang of the refund that the unit writes for the player (the rest goes to the box in the same unit)
            var unknown = false;
            p.BeginYang();
            p.Bag.Mark(item);
            try
            {
                using var move = MoveScope.Begin(MoveReason.MarketWithdrawn);
                using var unit = p.BeginCommitUnit();
                p.WriteBehind!.ExpectMarketHold(p.Player.Id, number, holder, p.Session);
                if (placed)
                {
                    p.WriteBehind.SealMarketListing(p.Player.Id, listing, holder, WriteBehindQueue.MarketSeal.Delete,
                        session: p.Session);
                    p.QueueItem(item);
                }
                else
                {
                    p.WriteBehind.SealMarketListing(p.Player.Id, listing, holder, WriteBehindQueue.MarketSeal.Box, p.Session, account,
                        MarketBoxReason.Withdrawn);
                }

                if (refund > 0) given = ReserveYang(p, account, refund);
                committing = true;
                await unit.CommitAsync();
                sealedByUs = true;
                // the yang comes only when the write is known: nothing was spent against it, and nothing is taken back on a refusal
                CreditYang(p, account, given);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                // the hold is not ours any more if the unit was refused for it; an unknown outcome keeps it (it expires)
                sealedByUs = e is WriteOutcomeUnknownException;
                if (p.KnownNotWritten(e, committing, "market withdrawal", conflictWroteNothing: true))
                {
                    if (placed) p.Inventory.RemoveItem(item);
                    p.SendPoints();
                    Say(p, e is StorageConflictException ? Texts.Market.NotYours : Texts.Market.Closed);
                    if (e is StorageConflictException) sealedByUs = true; // somebody else holds it: not ours to release
                }
                else
                {
                    unknown = true;
                }

                return;
            }
            finally
            {
                p.EndYang(unknown);
                p.Bag.Unmark(item);
            }

            if (refund > 0) EconomyMeter.Yang(MoveReason.MarketWithdrawn, refund);
            if (placed) p.SendItem(item);
            p.SendPoints();
            Say(p, placed ? Texts.Market.Withdrawn : Texts.Market.WithdrawnToBox, NameOf(listing.Vnum));
            if (placed) await p.ForgetCachedItemAsync(item);
        }
        finally
        {
            p.MarketBusy = false;
            if (!sealedByUs) await ReleaseAsync(repo, number, holder);
        }
    }

    /// <summary>
    /// In the unit: what fits under the yang limit goes into the player's row in the unit (memory gets it when the write is known), and the rest
    /// into the balance in the same unit. The part that can fail comes first: nothing is held if it does.
    /// </summary>
    private static long ReserveYang(PlayerEntity p, Guid account, long amount)
    {
        var give = Math.Clamp(YangLimit.Max - 1 - (long)p.Player.Gold, 0, amount);
        if (give < amount) p.WriteBehind!.AddMarketBalance(p.Player.Id, account, amount - give, p.Session);
        if (give > 0) p.QueueYangSnapshot(give);
        return give;
    }

    /// <summary>
    /// The yang of a written unit enters memory when the write is known, and what fits under the yang limit <b>at that moment</b> goes to
    /// the player: yang that came meanwhile may have used the room, and the rest goes back to the balance of the box
    /// </summary>
    private static void CreditYang(PlayerEntity p, Guid account, long amount)
    {
        var give = Math.Clamp(YangLimit.Max - 1 - (long)p.Player.Gold, 0, amount);
        p.AddPoint(EPoint.GOLD, (int)give);
        if (give < amount) p.WriteBehind?.AddMarketBalance(p.Player.Id, account, amount - give, p.Session);
    }

    /// <summary>
    /// A refused unit that had taken yang in memory (the database kept it): the player gets back what fits under the limit, and the rest goes
    /// to the balance as a write of its own (the session goes on after a conflict; after a dead letter that write is dropped with the session,
    /// and the database has the yang as it was)
    /// </summary>
    internal static void GiveBack(PlayerEntity p, Guid account, long amount) => CreditYang(p, account, amount);

    private async Task ReleaseAsync(IMarketRepository repo, uint number, Guid holder)
    {
        try
        {
            await repo.ReleaseAsync(number, holder);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            logger.LogWarning(e, "The hold on market listing {Number} was not let go: it expires by itself", number);
        }
    }

    /// <summary>One collection every <see cref="MarketOptions.CollectWaitSeconds"/> per player: each one flushes the write queue</summary>
    private bool Paced(PlayerEntity p, MarketOptions o)
    {
        var now = time.GetTimestamp();
        if (p.MarketLastCollect != 0 && time.GetElapsedTime(p.MarketLastCollect, now).TotalSeconds < o.CollectWaitSeconds)
        {
            p.SendText(Texts.Market.Slow);
            return false;
        }

        p.MarketLastCollect = now;
        return true;
    }

    // ---- collecting the yang

    /// <summary>
    /// Three steps (see the design): take from the balance in a short transaction of its own, credit the character on the tick when it
    /// still fits, seal in one unit that deletes the take. A take that is not sealed goes back to the balance by time (and at once when
    /// it cannot be paid). Two characters of one account collecting together never make a unit fail: the take is a conditional update.
    /// </summary>
    /// <returns>True: collected. False: there is nothing to collect (the caller says it). Null: refused, and the player was told why</returns>
    private async Task<bool?> CollectYangAsync(PlayerEntity p, IMarketRepository repo, Guid account)
    {
        var o = Settings;
        var balance = await repo.BalanceAsync(account);
        if (balance <= 0) return false;
        var take = Math.Min(balance, YangLimit.Max - 1 - (long)p.Player.Gold);
        if (take <= 0)
        {
            Say(p, Texts.Market.PurseFull, balance);
            return null;
        }

        var started = time.GetTimestamp();
        var row = await repo.TakeAsync(account, take, o.HoldSeconds);
        if (row is null) return false; // the other character was faster

        var sealedIt = false;
        var yangOpen = false;
        var unknown = false;
        try
        {
            // the world moved during the wait; and a third of the time must be left for the seal
            var room = YangLimit.Max - 1 - (long)p.Player.Gold;
            if (WhyNot(p, true) is not null || room < take || time.GetElapsedTime(started).TotalSeconds > o.HoldSeconds * 2.0 / 3.0)
            {
                Say(p, Texts.Market.Window);
                return null;
            }

            var committing = false;
            long given = 0;
            p.BeginYang();
            yangOpen = true;
            try
            {
                using var move = MoveScope.Begin(MoveReason.MarketYangCollected);
                using var unit = p.BeginCommitUnit();
                p.WriteBehind!.SealMarketTake(p.Player.Id, row.Id, p.Session);
                given = ReserveYang(p, account, take); // written with the seal; in memory when the write is known; what does not fit goes to the balance in this unit
                committing = true;
                await unit.CommitAsync();
                sealedIt = true;
                CreditYang(p, account, given);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                sealedIt = e is WriteOutcomeUnknownException; // the take stays: its time gives it back, or the unit was written
                if (p.KnownNotWritten(e, committing, "market yang collection", conflictWroteNothing: true))
                {
                    p.SendPoints();
                    Say(p, e is StorageConflictException ? Texts.Market.TooLate : Texts.Market.Closed);
                }
                else
                {
                    unknown = true;
                }

                return null;
            }
        }
        finally
        {
            if (yangOpen) p.EndYang(unknown);
            if (!sealedIt) await ReturnTakeAsync(repo, row.Id);
        }

        p.SendPoints();
        Say(p, Texts.Market.YangCollected, take);
        return true;
    }

    private async Task ReturnTakeAsync(IMarketRepository repo, Guid id)
    {
        try
        {
            await repo.ReturnTakeAsync(id);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            logger.LogWarning(e, "A market take {Take} was not given back now; its time will", id);
        }
    }

    // ---- buying

    /// <summary>When the day of the limits began: 06:00 in the time zone of the server, as the quests (in UTC, to compare with the sales)</summary>
    internal DateTime DayStartUtc()
    {
        var zone = time.LocalTimeZone;
        var start = (time.GetLocalNow() - TimeSpan.FromHours(6)).Date + TimeSpan.FromHours(6);
        return TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(start, DateTimeKind.Unspecified), zone);
    }

    /// <summary>The warnings for the staff (no action): a price far from the usual one, and the same two accounts selling to each other again and again</summary>
    private async Task WarnTheStaffAsync(IMarketRepository repo, MarketListing listing, long price, Guid buyer)
    {
        try
        {
            var o = Settings;
            var unit = price / Math.Max(1, (int)listing.Count);
            if (await repo.UsualPriceAsync(listing.Vnum, 10) is { } usual && usual > 0 &&
                (unit * o.UsualPriceFactor < usual || unit > usual * o.UsualPriceFactor))
            {
                await WarnAsync(listing.SellerAccountId, buyer, "price", Texts.Market.WarnPrice, listing.Vnum, unit, usual, listing.Number, buyer,
                    listing.SellerAccountId);
            }

            var between = await repo.SalesBetweenAsync(buyer, listing.SellerAccountId, DayStartUtc());
            if (between >= o.RepeatedSalesWarning)
            {
                await WarnAsync(listing.SellerAccountId, buyer, "pair", Texts.Market.WarnPair, between, buyer, listing.SellerAccountId);
            }
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            logger.LogWarning(e, "The market's checks for the staff failed for listing {Number}", listing.Number);
        }
    }

    /// <summary>
    /// A line in the log and on the screen of the staff who are playing, with the account ids; at most one for the same pair and kind in an hour
    /// (the shared cache; without it, every time). It stops nothing: a person looks.
    /// </summary>
    /// <summary>
    /// The code after an await of a request already runs on the tick (the handlers run under its synchronization context), but what touches the
    /// world is queued for it all the same when this is not the tick, so that a change of how the flows run cannot make it touch the world from another thread.
    /// </summary>
    private void OnTick(Action work)
    {
        if (simulation is { IsRunning: true, IsCurrent: false })
        {
            _ = simulation.RunAsync(() =>
            {
                work();
                return Task.CompletedTask;
            });
            return;
        }

        work();
    }

    private async Task WarnAsync(Guid seller, Guid buyer, string kind, Text text, params object[] args)
    {
        var (a, b) = seller.CompareTo(buyer) < 0 ? (seller, buyer) : (buyer, seller);
        var key = $"market:warn:{kind}:{a:N}:{b:N}";
        var cache = cacheManager?.Shared;
        if (cache is not null && !await cache.SetIfAbsentAsync(key, 1, TimeSpan.FromHours(1))) return;
        logger.LogWarning("Market warning {Kind} ({Text}): {Args}", kind, text.Id, args);
        OnTick(() =>
        {
            foreach (var staff in world.GetPlayers().OfType<PlayerEntity>().Where(x => commands is not null && commands.CanUseCommand(x, "market_review")))
                staff.SendText(text, args);
        });
    }

    /// <summary>A listing far below the usual price (10 sales or more) warns the staff at once; it is neither held nor refused, honest bargains exist</summary>
    private async Task WarnLowListingAsync(IMarketRepository repo, MarketListing row, long price, Guid account)
    {
        try
        {
            var unit = price / Math.Max(1, (int)row.Count);
            if (await repo.UsualPriceAsync(row.Vnum, 10) is { } usual && usual > 0 && unit * Settings.UsualPriceFactor < usual)
            {
                await WarnAsync(account, account, "listing", Texts.Market.WarnListing, row.Vnum, unit, usual, await repo.NumberOfAsync(row.ItemId) ?? 0, account);
            }
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            logger.LogWarning(e, "The check of the price of a listing for the staff failed");
        }
    }

    /// <summary>At login: what arrived in the box while the account was away, once for each row</summary>
    public async Task AnnounceAsync(PlayerEntity p)
    {
        if (!Settings.Enabled || p.Connection.AccountId is not { } account) return;
        try
        {
            using var scope = p.CreateMarketScope();
            var repo = scope.ServiceProvider.GetRequiredService<IMarketRepository>();
            var (things, yang) = await repo.AnnounceBoxAsync(account);
            if (things > 0 || yang > 0) Say(p, Texts.Market.Arrived, things, yang);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            logger.LogWarning(e, "The market notice at login failed for {Player}", p.Player.Id);
        }
    }

    public async Task BuyAsync(PlayerEntity p, uint number, long price)
    {
        if (!Gate(p, out var repo, out var account, out var scope)) return;
        using var _ = scope;
        var o = Settings;
        if (price < o.MinPrice || price > o.MaxPrice)
        {
            Say(p, Texts.Market.Gone);
            return;
        }

        if (p.Player.Gold < price)
        {
            Say(p, Texts.Market.NoYang);
            return;
        }

        if (await IsCoolingAsync(p, account))
        {
            Say(p, Texts.Market.Cooling);
            return;
        }

        p.MarketBusy = true;
        var holder = Guid.NewGuid();
        var done = false;
        var held = false;
        var bought = false;
        try
        {
            var pre = await repo.FindAsync(number);
            var seen = pre is not null && pre.State != MarketState.Box && pre.EndsAt > await repo.NowAsync() &&
                       pre.VisibleAt <= await repo.NowAsync();
            if (pre is not null && Bound(pre.Vnum))
            {
                Say(p, Texts.Market.Gone); // the server bound it to its owner after it was listed: nobody buys it, and the job ends it
                return;
            }

            if (pre is not null && pre.SellerAccountId == account)
            {
                Say(p, Texts.Market.Own);
                return;
            }

            if (seen && pre!.Price != price)
            {
                Say(p, Texts.Market.Changed);
                return;
            }

            if ((await repo.BalanceInfoAsync(account)).Frozen)
            {
                Say(p, Texts.Market.Closed);
                return;
            }

            var (_, things) = await repo.CountAsync(account);
            var holds = await repo.OpenHoldsAsync(account);
            if (holds >= o.MaxHoldsOpen)
            {
                Say(p, Texts.Market.Window);
                return;
            }

            // from the database: the cache only makes it faster, and a lost cache cannot reset what guards the money
            var sales = await repo.SalesSinceAsync(account, DayStartUtc());
            if (sales.Purchases + holds >= o.PurchasesPerDay)
            {
                Say(p, Texts.Market.Day);
                return;
            }

            // a hold that is open counts as a purchase for the yang too: holds cannot start many purchases that are not counted yet
            if (sales.Yang + await repo.OpenHoldYangAsync(account) + price > o.MaxYangPerDay)
            {
                Say(p, Texts.Market.MoneyDay);
                return;
            }

            if (sales.LastPurchase is { } lastBuy && (await repo.NowAsync() - lastBuy).TotalSeconds < o.PurchaseWaitSeconds)
            {
                Say(p, Texts.Market.Slow);
                return;
            }

            // the claim first: nothing is changed before its answer
            var started = time.GetTimestamp();
            var (busy, listing) = await HoldAsync(p, repo, number, holder, MarketHoldKind.Buy, account, o.HoldSeconds, price);
            if (busy) return;
            held = listing is not null;
            if (listing is null)
            {
                Say(p, seen ? Texts.Market.TooLate : Texts.Market.Gone); // somebody else was faster, or it is not on sale
                return;
            }

            // a seller under a ban or a suspension does not sell while it runs
            // the answer is the one of a plain lost race: nobody can find out who is banned by trying
            if (await SellerBlockedAsync(p.CreateMarketScope, listing.SellerAccountId) is not { } blocked)
            {
                Say(p, Texts.Market.Later); // the auth server did not answer: the hold goes, nothing was changed
                return;
            }

            if (blocked)
            {
                Say(p, seen ? Texts.Market.TooLate : Texts.Market.Gone); // the code of a lost race, whatever the reason
                return;
            }

            // the wait took time: everything again, with no await up to the unit; and a third of the hold must be left
            if (time.GetElapsedTime(started).TotalSeconds > o.HoldSeconds * 2.0 / 3.0 || p.Player.Gold < price || WhyNot(p, true) is not null)
            {
                Say(p, p.Player.Gold < price ? Texts.Market.NoYang : WhyNot(p, true) ?? Texts.Market.Window);
                return;
            }

            var item = listing.ToItem();
            var placed = ((Inventory)p.Inventory).TryPlaceFirstFree(item);
            if (!placed && things >= o.MaxTogether)
            {
                Say(p, Texts.Market.Full, o.MaxTogether);
                return;
            }

            var fee = FeeOf(price, o.SaleFeePercent);
            var committing = false;
            var unknown = false;
            p.BeginYang(); // no snapshot of the player is written on its own until the outcome of the unit is known
            p.Bag.Mark(item);
            try
            {
                using var move = MoveScope.Begin(MoveReason.MarketBought);
                using var unit = p.BeginCommitUnit();
                p.WriteBehind!.ExpectMarketHold(p.Player.Id, number, holder, p.Session);
                if (placed)
                {
                    p.WriteBehind.SealMarketListing(p.Player.Id, listing, holder, WriteBehindQueue.MarketSeal.Delete, session: p.Session);
                    p.QueueItem(item);
                }
                else
                {
                    p.WriteBehind.SealMarketListing(p.Player.Id, listing, holder, WriteBehindQueue.MarketSeal.Box, p.Session, account,
                        MarketBoxReason.Bought);
                }

                using (p.AssemblingYang()) p.AddPoint(EPoint.GOLD, -(int)price); // the unit's own snapshot
                p.WriteBehind.AddMarketBalance(p.Player.Id, listing.SellerAccountId, price - fee, p.Session);
                p.WriteBehind.RecordMarketSale(p.Player.Id, new MarketSale
                {
                    Vnum = listing.Vnum, Count = listing.Count, Price = price, Fee = fee, SellerAccountId = listing.SellerAccountId,
                    BuyerAccountId = account, Source = MarketSaleSource.Market,
                }, p.Session);
                committing = true;
                await unit.CommitAsync();
                done = true;
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                done = e is WriteOutcomeUnknownException or StorageConflictException; // not ours to let go
                if (p.KnownNotWritten(e, committing, "market purchase", conflictWroteNothing: true))
                {
                    if (placed) p.Inventory.RemoveItem(item);
                    GiveBack(p, account, price); // what fits under the limit; the surplus goes to the balance
                    p.SendPoints();
                    Say(p, e is StorageConflictException ? Texts.Market.TooLate : Texts.Market.Closed);
                }
                else
                {
                    unknown = true;
                }

                return;
            }
            finally
            {
                p.EndYang(unknown);
                p.Bag.Unmark(item);
            }

            EconomyMeter.Yang(MoveReason.MarketBought, -fee); // 4 %: the rest waits in the box of the seller
            if (placed) p.SendItem(item);
            p.SendPoints();
            var name = NameOf(listing.Vnum);
            if (placed) Say(p, Texts.Market.Bought, name, price);
            else Say(p, Texts.Market.BoughtBox, name);
            if (placed) await p.ForgetCachedItemAsync(item);
            bought = true;
            await TellTheSellerAsync(repo, listing, price);
            await WarnTheStaffAsync(repo, listing, price, account);
        }
        finally
        {
            p.MarketBusy = false;
            if (held && !bought) await CountHoldWithoutPurchaseAsync(p, account); // five in an hour and the account rests
            if (!done) await ReleaseAsync(repo, number, holder);
        }
    }

    /// <summary>
    /// The claim of a listing. The repository tries it again when the database rolls it back (a deadlock, a lock that ran out); if it still fails
    /// for that reason, nothing was changed and the player reads "later": never a charge, never a silent nothing.
    /// </summary>
    private async Task<(bool Busy, MarketListing? Listing)> HoldAsync(PlayerEntity p, IMarketRepository repo, uint number, Guid holder,
        MarketHoldKind kind, Guid account, int holdSeconds, long price = 0)
    {
        try
        {
            return (false, await repo.TryHoldAsync(number, holder, kind, account, holdSeconds, price));
        }
        catch (Exception e) when (TransientFailures.IsTransient(e))
        {
            logger.LogWarning(e, "The claim of market listing {Number} was refused by the database after several attempts", number);
            Say(p, Texts.Market.Later);
            return (true, null);
        }
    }

    private static string CoolingKey(Guid account) => $"market:cool:{account:N}";

    private async Task<bool> IsCoolingAsync(PlayerEntity p, Guid account)
    {
        if (p.SharedCache is not { } cache) return false;
        try
        {
            return await cache.ExistsAsync(CoolingKey(account)) > 0;
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            logger.LogWarning(e, "The rest of account {Account} was not read", account);
            return false;
        }
    }

    private async Task CountHoldWithoutPurchaseAsync(PlayerEntity p, Guid account)
    {
        if (p.SharedCache is not { } cache) return;
        var o = Settings;
        try
        {
            var hour = time.GetUtcNow().ToUnixTimeSeconds() / 3600;
            var count = await cache.IncrAsync($"market:holds:{account:N}:{hour}", TimeSpan.FromSeconds(3601));
            if (count >= o.HoldsWithoutPurchase) await cache.SetAsync(CoolingKey(account), 1, TimeSpan.FromMinutes(o.CoolingMinutes));
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            logger.LogWarning(e, "The holds without a purchase of account {Account} were not counted", account);
        }
    }

    /// <summary>At once, if the seller is playing on this process; the others see it in the box (and the login summary of ME4)</summary>
    private async Task TellTheSellerAsync(IMarketRepository repo, MarketListing listing, long price)
    {
        try
        {
            var balance = await repo.BalanceAsync(listing.SellerAccountId);
            OnTick(() => world.GetPlayerByPid(listing.SellerPlayerId)?.SendText(Texts.Market.Sold, NameOf(listing.Vnum), price, balance));
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            logger.LogWarning(e, "The seller of market listing {Number} was not told", listing.Number);
        }
    }

    // ---- the window (ME5): one reply for every request

    private static readonly Dictionary<string, MarketCode> Codes = new()
    {
        [Texts.Market.Listed.Id] = MarketCode.Listed, [Texts.Market.Withdrawn.Id] = MarketCode.Withdrawn,
        [Texts.Market.WithdrawnToBox.Id] = MarketCode.WithdrawnToBox, [Texts.Market.Bought.Id] = MarketCode.Bought,
        [Texts.Market.BoughtBox.Id] = MarketCode.BoughtToBox, [Texts.Market.Collected.Id] = MarketCode.CollectedItems,
        [Texts.Market.YangCollected.Id] = MarketCode.CollectedYang, [Texts.Market.Closed.Id] = MarketCode.Closed,
        [Texts.Market.Level.Id] = MarketCode.Level, [Texts.Market.Dead.Id] = MarketCode.Dead, [Texts.Market.Duel.Id] = MarketCode.Duel,
        [Texts.Market.Fight.Id] = MarketCode.Fight, [Texts.Market.Window.Id] = MarketCode.WindowOpen, [Texts.Market.Busy.Id] = MarketCode.Busy,
        [Texts.Market.Slow.Id] = MarketCode.TooFast, [Texts.Market.Day.Id] = MarketCode.DayLimit,
        [Texts.Market.MoneyDay.Id] = MarketCode.YangLimit, [Texts.Market.Gone.Id] = MarketCode.NotOnSale,
        [Texts.Market.NoYang.Id] = MarketCode.NoYang, [Texts.Market.TooLate.Id] = MarketCode.TooLate,
        [Texts.Market.Full.Id] = MarketCode.BoxFull, [Texts.Market.Item.Id] = MarketCode.BadItem, [Texts.Market.Price.Id] = MarketCode.BadPrice,
        [Texts.Market.Days.Id] = MarketCode.BadDays, [Texts.Market.TooMany.Id] = MarketCode.TooManyListings,
        [Texts.Market.NothingToCollect.Id] = MarketCode.NothingToCollect, [Texts.Market.NotYours.Id] = MarketCode.NotYours,
        [Texts.Market.Space.Id] = MarketCode.NoSpace, [Texts.Market.Own.Id] = MarketCode.OwnListing, [Texts.Market.Changed.Id] = MarketCode.PriceChanged, [Texts.Market.Cooling.Id] = MarketCode.TooFast, [Texts.Market.Later.Id] = MarketCode.Failed, [Texts.Market.PurseFull.Id] = MarketCode.PurseFull,
    };

    /// <summary>Says a line of the market to the player and remembers it: the reply code of a window request is made from the last one</summary>
    /// <summary>The key of the last text the market said in ONE request: each <see cref="ActAsync"/> has a box of its own, so a second packet cannot change the answer of the first</summary>
    private sealed class LastSaid
    {
        public string? Key;
    }

    private static readonly AsyncLocal<LastSaid?> Said = new();

    private static void Say(PlayerEntity p, Text text, params object[] args)
    {
        if (Said.Value is { } box) box.Key = text.Id;
        switch (args.Length)
        {
            case 0: p.SendText(text); break;
            case 1: p.SendText(text, args[0]); break;
            case 2: p.SendText(text, args[0], args[1]); break;
            default: p.SendText(text, args[0], args[1], args[2]); break;
        }
    }

    /// <summary>A request that no window sends counts on the abuse counter of the connection, as a dropped packet does</summary>
    private void CountInvalid(PlayerEntity p)
    {
        Interlocked.Increment(ref _invalidCounted);
        (p.Connection as GameConnection)?.CountInvalidPacket();
    }

    private long _invalidCounted;

    /// <summary>How many requests were counted as not valid in this process (tests read it)</summary>
    internal long InvalidCounted => Interlocked.Read(ref _invalidCounted);

    private static void Reply(PlayerEntity p, uint request, MarketCode code, uint number = 0) =>
        p.Connection.Send(new MarketReply { Request = request, Code = (ushort)code, Ok = (byte)(code < MarketCode.Closed ? 1 : 0), Number = number });

    /// <summary>An action of the window: the same flows as the commands, answered with one reply with a code</summary>
    public async Task ActAsync(PlayerEntity p, MarketAct act)
    {
        var said = Said.Value = new LastSaid();
        var before = (uint)0;
        switch ((MarketActKind)act.Kind)
        {
            case MarketActKind.Sell:
                await SellAsync(p, act.Cell, act.Price, act.Days == 3 ? 3 : act.Days);
                break;
            case MarketActKind.Withdraw:
                before = act.Number;
                if (act.Number == 0) CountInvalid(p); // no listing has number 0; the flow answers as for any listing that is not there
                await WithdrawAsync(p, act.Number);
                break;
            case MarketActKind.Buy: before = act.Number; if (act.Number == 0) CountInvalid(p); await BuyAsync(p, act.Number, act.Price); break;
            case MarketActKind.CollectItems: await CollectAsync(p, Collecting.Items, act.Number); break;
            case MarketActKind.CollectYang: await CollectAsync(p, Collecting.Yang, 0); break;
            default: CountInvalid(p); Reply(p, act.Request, MarketCode.BadRequest); return;
        }

        var code = said.Key is { } key && Codes.TryGetValue(key, out var found) ? found : MarketCode.Failed;
        Reply(p, act.Request, code, before);
        if (code < MarketCode.Closed) index.Changed();
        if (code < MarketCode.Closed) await SendStatusAsync(p, act.Request); // a refusal changes nothing the window shows, and costs reads
    }

    /// <summary>One look (open, quote, own lists) each third of the attempt wait per player, in memory, before any database call</summary>
    private bool LookPaced(PlayerEntity p)
    {
        var now = time.GetTimestamp();
        if (p.MarketLastLook != 0 && time.GetElapsedTime(p.MarketLastLook, now).TotalMilliseconds < Settings.AttemptWaitMilliseconds / 3.0) return false;
        p.MarketLastLook = now;
        return true;
    }

    /// <summary>The counts and limits of the window</summary>
    public async Task OpenAsync(PlayerEntity p, uint request)
    {
        if (!Settings.Enabled || p.Connection.AccountId is null)
        {
            Reply(p, request, MarketCode.Closed);
            return;
        }

        if (!LookPaced(p))
        {
            Reply(p, request, MarketCode.TooFast);
            return;
        }

        await SendStatusAsync(p, request);
        Reply(p, request, MarketCode.Done);
    }

    private async Task SendStatusAsync(PlayerEntity p, uint request)
    {
        if (p.Connection.AccountId is not { } account) return;
        var o = Settings;
        try
        {
            using var scope = p.CreateMarketScope();
            var repo = scope.ServiceProvider.GetRequiredService<IMarketRepository>();
            var (listings, things) = await repo.CountAsync(account);
            var sales = await repo.SalesSinceAsync(account, DayStartUtc());
            var holds = await repo.OpenHoldsAsync(account);
            var listed = await repo.ListedSinceAsync(account, DayStartUtc());
            p.Connection.Send(new MarketStatus
            {
                Request = request, Listings = (byte)Math.Min(listings, 255), MaxListings = (byte)Math.Min(o.MaxListings, 255),
                Things = (byte)Math.Min(things, 255), MaxThings = (byte)Math.Min(o.MaxTogether, 255),
                ListedToday = (ushort)Math.Min(listed, ushort.MaxValue), MaxListedToday = (ushort)Math.Min(o.MaxListingsPerDay, ushort.MaxValue),
                PurchasesLeftToday = (ushort)Math.Clamp(o.PurchasesPerDay - sales.Purchases - holds, 0, ushort.MaxValue),
                YangLeftToday = (ulong)Math.Max(0, o.MaxYangPerDay - sales.Yang), BoxYang = (ulong)Math.Max(0, await repo.BalanceAsync(account)),
                WaitSeconds = (byte)Math.Clamp(o.PurchaseWaitSeconds, 0, 255), Enabled = 1,
            });
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            logger.LogWarning(e, "The market status of {Player} was not sent", p.Player.Id);
        }
    }

    /// <summary>What buying a listing would do, with no hold: the window asks it behind its own confirmation</summary>
    public async Task QuoteAsync(PlayerEntity p, uint request, uint number)
    {
        if (!Settings.Enabled || p.Connection.AccountId is not { } account)
        {
            Reply(p, request, MarketCode.Closed);
            return;
        }

        if (!LookPaced(p))
        {
            Reply(p, request, MarketCode.TooFast);
            return;
        }

        if (number == 0) CountInvalid(p);

        using var scope = p.CreateMarketScope();
        var repo = scope.ServiceProvider.GetRequiredService<IMarketRepository>();

        var o = Settings;
        var row = await repo.FindAsync(number);
        var now = await repo.NowAsync();
        var open = row is not null && row.State != MarketState.Box && row.EndsAt > now && row.VisibleAt <= now && row.SellerAccountId != account;
        var toBox = false;
        uint usual = 0;
        var banned = false;
        if (row is not null)
        {
            // the same work for every listing that exists (open, ended, in a box, the asker's own, banned): the answer is thrown away when it is not open
            var blockedSellers = await BlockedAmongAsync(p.CreateMarketScope, [row.SellerAccountId]);
            if (blockedSellers is null)
            {
                Say(p, Texts.Market.Later);
                Reply(p, request, MarketCode.Failed);
                return;
            }

            banned = blockedSellers.Count > 0;
            toBox = !((Inventory)p.Inventory).HasFreeSlotFor(row.ToItem());
            usual = (uint)Math.Min(uint.MaxValue, await repo.UsualPriceAsync(row.Vnum, 10) ?? 0);
        }

        if (!open || banned) (open, toBox, usual) = (false, false, 0); // answered as a listing that is gone

        p.Connection.Send(new MarketQuoteResult
        {
            Request = request, Number = number, Price = open ? (uint)Math.Min(uint.MaxValue, row!.Price) : 0, Fee = open ? (uint)Math.Min(uint.MaxValue, FeeOf(row!.Price, o.SaleFeePercent)) : 0,
            Open = (byte)(open ? 1 : 0), ToBox = (byte)(toBox ? 1 : 0), Usual = usual, Count = open ? row!.Count : (byte)0,
        });
        Reply(p, request, open ? MarketCode.Done : MarketCode.NotOnSale, number);
    }

    /// <summary>The search, a page of 25 of at most 100 results, from the copy in memory (it may be old; the hold decides)</summary>
    /// <summary>
    /// The searches of one account (all its characters) in the shared cache: they guard time, not money, so a lost cache only lets more through.
    /// Fixed windows: the count of the window is the key. False when one of the three limits is reached.
    /// </summary>
    private readonly SemaphoreSlim _searching = new(3); // at most three searches at once

    private readonly ConcurrentDictionary<Guid, (long Second, long Minute, int InMinute)> _searchFloor = new();

    /// <summary>The floor of the search limits, per account and per process: the wait between two searches and the count of the minute</summary>
    private bool FloorAllows(Guid account, long seconds)
    {
        var o = Settings;
        if (_searchFloor.Count > 20_000) _searchFloor.Clear();
        var allowed = true;
        _searchFloor.AddOrUpdate(account, _ => (seconds, seconds / 60, 1), (_, last) =>
        {
            var minute = seconds / 60;
            var count = last.Minute == minute ? last.InMinute + 1 : 1;
            if (seconds - last.Second < Math.Max(1, o.SearchWaitSeconds) || count > o.SearchesPerMinute)
            {
                allowed = false;
                return (last.Second, minute, count); // a refused search does not move the wait
            }

            return (seconds, minute, count);
        });
        return allowed;
    }

    /// <summary>Gives back the search the floor counted (the server was busy, not the player)</summary>
    private void FloorRefund(Guid account)
    {
        if (_searchFloor.TryGetValue(account, out var last)) _searchFloor[account] = (last.Second - Math.Max(1, Settings.SearchWaitSeconds), last.Minute, Math.Max(0, last.InMinute - 1));
    }

    private async Task<bool> SearchAllowedAsync(PlayerEntity p, Guid account)
    {
        var o = Settings;
        var seconds = time.GetUtcNow().ToUnixTimeSeconds();
        if (!FloorAllows(account, seconds)) return false; // in memory, always: without the shared cache, or when it fails, this still holds
        if (p.SharedCache is not { } cache) return true;
        try
        {
            var wait = Math.Max(1, o.SearchWaitSeconds);
            // a call that hangs ends after 2 seconds: the floor in memory holds meanwhile
            var limit = TimeSpan.FromSeconds(2);
            if (await cache.IncrAsync($"market:search:{account:N}:w{seconds / wait}", TimeSpan.FromSeconds(wait + 1)).AsTask().WaitAsync(limit) > 1) return false;
            if (await cache.IncrAsync($"market:search:{account:N}:m{seconds / 60}", TimeSpan.FromSeconds(61)).AsTask().WaitAsync(limit) > o.SearchesPerMinute) return false;
            return await cache.IncrAsync($"market:search:{account:N}:h{seconds / 3600}", TimeSpan.FromSeconds(3601)).AsTask().WaitAsync(limit) <= o.SearchesPerHour;
        }
        catch (Exception e) when (e is not OperationCanceledException || e is TaskCanceledException || e is TimeoutException)
        {
            logger.LogWarning(e, "The searches of account {Account} were not counted", account);
            return true;
        }
    }

    public async Task SearchAsync(PlayerEntity p, MarketSearch s, DateTime nowUtc)
    {
        if (!Settings.Enabled || p.Connection.AccountId is not { } account)
        {
            Reply(p, s.Request, MarketCode.Closed);
            return;
        }

        if (WhyNotLooking(p) is { } why)
        {
            Say(p, why);
            Reply(p, s.Request, Codes.GetValueOrDefault(why.Id, MarketCode.Failed));
            return;
        }

        // all the places taken: "slow" without counting the search (the shared cache cannot give a count back)
        if (_searching.CurrentCount == 0)
        {
            Reply(p, s.Request, MarketCode.TooFast);
            return;
        }

        using var scope = p.CreateMarketScope(); // no repository here: the copy has the usual prices, and a search that made one would build a database context on the tick for nothing

        if (!await SearchAllowedAsync(p, account))
        {
            Reply(p, s.Request, MarketCode.TooFast);
            return;
        }

        if (s.ItemSubtype != 255 && s.ItemType == 255)
        {
            CountInvalid(p);
            Reply(p, s.Request, MarketCode.BadRequest); // a kind needs its group
            return;
        }

        MarketCopy copy;
        try
        {
            copy = await index.CopyAsync(p.CreateMarketScope).WaitAsync(TimeSpan.FromSeconds(Math.Max(1, Settings.SanctionWaitSeconds)));
        }
        catch (Exception e) when (e is not OperationCanceledException || e is TaskCanceledException)
        {
            logger.LogError(e, "The market copy could not be loaded");
            Say(p, Texts.Market.Later);
            Reply(p, s.Request, MarketCode.Failed);
            return;
        }

        // the listings of a seller under a ban or a suspension are not shown, and nothing says why
        HashSet<Guid>? hidden = null;
        if (copy.Sellers.Length > 0)
        {
            hidden = await BlockedAmongAsync(p.CreateMarketScope, copy.Sellers);
            if (hidden is null)
            {
                Say(p, Texts.Market.Later); // showing the listings of a banned seller is worse than showing nothing
                Reply(p, s.Request, MarketCode.Failed);
                return;
            }
        }

        // the copy is immutable and the search reads no world state: it runs on the pool, a few at once, and only the answer comes back to the tick
        var filter = new MarketFilter(s.Job, s.ItemType, s.ItemSubtype, s.MinLevel, s.MaxLevel, s.MinPrice, s.MaxPrice, s.ItemName, options.Value.Lycan.Enabled);
        // a place only around the search itself (a few milliseconds): nothing that waits on the cache, the sanctions or the database holds one
        if (!await _searching.WaitAsync(TimeSpan.FromMilliseconds(250)))
        {
            FloorRefund(account); // busy: it does not cost a search
            Reply(p, s.Request, MarketCode.TooFast);
            return;
        }

        IReadOnlyList<MarketListing> rows;
        try
        {
            rows = await Task.Run(() => MarketIndex.Search(copy, filter, account, nowUtc, hidden));
        }
        finally
        {
            _searching.Release();
        }

        if (p.IsGone) return; // left while the search ran: nothing to answer
        var pages = Math.Max(1, (rows.Count + MarketIndex.PageSize - 1) / MarketIndex.PageSize);
        var page = Math.Min((int)s.Page, pages - 1);
        var entries = new List<MarketEntry>();
        foreach (var row in rows.Skip(page * MarketIndex.PageSize).Take(MarketIndex.PageSize))
        {
            entries.Add(await EntryOfAsync(null, row, (uint)Math.Max(0, (row.EndsAt - nowUtc).TotalSeconds), 0, copy.Usual, p.Empire, p.Language));
        }

        p.Connection.Send(new MarketPage { Request = s.Request, Kind = 0, Page = (ushort)page, Pages = (ushort)pages, Entries = [.. entries] });
        Reply(p, s.Request, MarketCode.Done);
    }

    /// <summary>Looking (searching) is allowed in more places than acting: not while dead? yes; not in a duel, not while leaving</summary>
    private static Text? WhyNotLooking(PlayerEntity p) => p.IsGone ? Texts.Market.Window : p.InDuel ? Texts.Market.Duel : null;

    /// <summary>
    /// A kingdom's market is one market, but a name is shown only to its own kingdom: the others read the name of the kingdom. The asker's own
    /// listings (<paramref name="viewer"/> null) show the name.
    /// </summary>
    private static string SellerShown(MarketListing row, EEmpire? viewer, Language language) =>
        viewer is null || row.SellerEmpire is null || row.SellerEmpire == viewer ? row.SellerName : Texts.KingdomColour(row.SellerEmpire.Value).Format(language);

    private static async Task<MarketEntry> EntryOfAsync(IMarketRepository? repo, MarketListing row, uint seconds, byte flags,
        IReadOnlyDictionary<uint, uint>? usual = null, EEmpire? viewer = null,
        Language language = Language.Pt)
    {
        var entry = new MarketEntry
        {
            Number = row.Number, ItemId = row.Vnum, Count = row.Count, Price = (uint)Math.Min(uint.MaxValue, row.Price),
            Unit = (uint)(row.Price / Math.Max(1, (int)row.Count)), Seconds = seconds, Flags = flags, Seller = SellerShown(row, viewer, language),
            Usual = usual is not null ? usual.GetValueOrDefault(row.Vnum) : (uint)Math.Min(uint.MaxValue, await repo!.UsualPriceAsync(row.Vnum, 10) ?? 0),
        };
        var item = row.ToItem();
        for (var i = 0; i < 3; i++) entry.Sockets[i] = (int)item.Sockets[i];
        for (var i = 0; i < 7; i++) entry.Bonuses[i] = new Pallasite.Game.Packets.General.ItemBonus { BonusId = item.Attributes[i].Type, Value = item.Attributes[i].Value };
        return entry;
    }

    /// <summary>The asker's own listings, box and sales (the sales are only the rows of the asker's account)</summary>
    public async Task OwnAsync(PlayerEntity p, uint request, byte kind)
    {
        if (!Settings.Enabled || p.Connection.AccountId is not { } account)
        {
            Reply(p, request, MarketCode.Closed);
            return;
        }

        if (!LookPaced(p))
        {
            Reply(p, request, MarketCode.TooFast);
            return;
        }

        using var scope = p.CreateMarketScope();
        var repo = scope.ServiceProvider.GetRequiredService<IMarketRepository>();

        var now = await repo.NowAsync();
        var entries = new List<MarketEntry>();
        switch (kind)
        {
            case 0:
                foreach (var row in (await repo.SellingAsync(account)).Take(MarketIndex.PageSize))
                {
                    entries.Add(await EntryOfAsync(repo, row, (uint)Math.Max(0, (row.EndsAt - now).TotalSeconds), 0));
                }

                break;
            case 1:
                foreach (var row in (await repo.BoxAsync(account)).Take(MarketIndex.PageSize))
                {
                    entries.Add(await EntryOfAsync(repo, row, 0, (byte)row.BoxReason));
                }

                break;
            case 2:
                foreach (var sale in await repo.OwnSalesAsync(account, now.AddDays(-14), 50))
                {
                    entries.Add(new MarketEntry
                    {
                        ItemId = sale.Vnum, Count = sale.Count, Price = (uint)Math.Min(uint.MaxValue, sale.Price),
                        Unit = (uint)Math.Min(uint.MaxValue, sale.Fee), Seconds = (uint)Math.Max(0, (now - sale.At).TotalSeconds),
                        Flags = (byte)(sale.Bought ? 1 : 0),
                    });
                }

                break;
            default:
                CountInvalid(p);
                Reply(p, request, MarketCode.BadRequest);
                return;
        }

        p.Connection.Send(new MarketPage { Request = request, Kind = (byte)(kind + 1), Page = 0, Pages = 1, Entries = [.. entries.Take(MarketIndex.PageSize)] });
        Reply(p, request, MarketCode.Done);
    }

    // ---- lists

    public async Task SalesAsync(PlayerEntity p)
    {
        if (!Gate(p, out var repo, out var account, out var scope, paced: false)) return;
        using var _ = scope;
        p.MarketBusy = true;
        try
        {
            var rows = await repo.SellingAsync(account);
            var now = await repo.NowAsync();
            if (rows.Count == 0) Say(p, Texts.Market.Nothing);
            foreach (var row in rows)
            {
                var left = Math.Max(0, (int)Math.Ceiling((row.EndsAt - now).TotalHours));
                Say(p, Texts.Market.SaleLine, $"#{row.Number} {NameOf(row.Vnum)} x{row.Count}", row.Price, left);
            }
        }
        finally
        {
            p.MarketBusy = false;
        }
    }

    public async Task BoxAsync(PlayerEntity p)
    {
        if (!Gate(p, out var repo, out var account, out var scope, paced: false)) return;
        using var _ = scope;
        p.MarketBusy = true;
        try
        {
            var rows = await repo.BoxAsync(account);
            var yang = await repo.BalanceAsync(account);
            if (yang > 0) Say(p, Texts.Market.BoxYang, yang);
            if (rows.Count == 0 && yang == 0) Say(p, Texts.Market.NothingToCollect);
            foreach (var row in rows) Say(p, Texts.Market.BoxLine, $"#{row.Number} {NameOf(row.Vnum)} x{row.Count}");
        }
        finally
        {
            p.MarketBusy = false;
        }
    }

    // ---- collecting

    /// <summary>What a collection takes</summary>
    public enum Collecting
    {
        All,
        Items,
        Yang,
    }

    public Task CollectAsync(PlayerEntity p) => CollectAsync(p, Collecting.All, 0);

    /// <summary>The items of the box (all, or one by its number) and/or the yang: two acts for the two buttons of the window</summary>
    public async Task CollectAsync(PlayerEntity p, Collecting what, uint number)
    {
        if (!Gate(p, out var repo, out var account, out var scope)) return;
        using var _ = scope;
        var o = Settings;
        if (!Paced(p, o)) return;
        if (await HeldAsync(p, repo, account)) return;
        p.MarketBusy = true;
        try
        {
            var yang = what == Collecting.Items ? false : await CollectYangAsync(p, repo, account);
            if (what == Collecting.Yang)
            {
                if (yang == false) Say(p, Texts.Market.NothingToCollect);
                return;
            }

            var rows = await repo.BoxAsync(account);
            if (number != 0) rows = [.. rows.Where(x => x.Number == number)];
            if (rows.Count == 0)
            {
                if (yang == false) Say(p, Texts.Market.NothingToCollect);
                return;
            }

            foreach (var row in rows.Take(CollectBatch))
            {
                if (p.IsGone || p.Dead) return;
                if (!await CollectOneAsync(p, repo, account, row.Number, o)) return;
            }
        }
        finally
        {
            p.MarketBusy = false;
        }
    }

    /// <summary>False: stop (no room, or the session ended)</summary>
    private async Task<bool> CollectOneAsync(PlayerEntity p, IMarketRepository repo, Guid account, uint number, MarketOptions o)
    {
        var holder = Guid.NewGuid();
        var done = false;
        try
        {
            var (busy, listing) = await HoldAsync(p, repo, number, holder, MarketHoldKind.Collect, account, o.HoldSeconds);
            if (busy) return false;
            if (listing is null) return true; // another character of the account was first: nothing here for this one

            var item = listing.ToItem();
            if (p.IsGone || p.Dead || !((Inventory)p.Inventory).TryPlaceFirstFree(item))
            {
                Say(p, Texts.Market.Space);
                return false;
            }

            var committing = false;
            p.Bag.Mark(item);
            try
            {
                using var move = MoveScope.Begin(MoveReason.MarketCollected);
                using var unit = p.BeginCommitUnit();
                p.WriteBehind!.ExpectMarketHold(p.Player.Id, number, holder, p.Session);
                p.WriteBehind.SealMarketListing(p.Player.Id, listing, holder, WriteBehindQueue.MarketSeal.Delete, session: p.Session);
                p.QueueItem(item);
                committing = true;
                await unit.CommitAsync();
                done = true;
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                done = e is WriteOutcomeUnknownException or StorageConflictException; // not ours to let go
                if (p.KnownNotWritten(e, committing, "market collection", conflictWroteNothing: true))
                {
                    p.Inventory.RemoveItem(item);
                    Say(p, e is StorageConflictException ? Texts.Market.NothingToCollect : Texts.Market.Closed);
                }

                return e is StorageConflictException;
            }
            finally
            {
                p.Bag.Unmark(item);
            }

            p.SendItem(item);
            Say(p, Texts.Market.Collected, NameOf(listing.Vnum));
            await p.ForgetCachedItemAsync(item);
            return true;
        }
        finally
        {
            if (!done) await ReleaseAsync(repo, number, holder);
        }
    }
}
