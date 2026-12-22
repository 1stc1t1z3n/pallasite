using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Extensions;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Game.Types.Monsters;
using Pallasite.API.Game.World;
using Pallasite.Game.Extensions;
using Pallasite.Game.Persistence;
using Pallasite.Game.Persistence.Entities;
using Pallasite.Game.PlayerUtils;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.Market;

/// <summary>
/// The player market, listing and taking back (docs/design/player-market.md, ME2). Every flow checks on the tick, waits for the database
/// with <c>BeginCommitUnit</c> and changes memory and client only after the database has answered. A listing is claimed with a hold (one
/// conditional update, off the tick, outside the write queue) before anything is changed.
/// ponytail: a committed unit waits for the batch of the whole write queue, not only for its own rows; one request waits as long as the
/// queue is long. Fine while the queue is short; a commit of its own for the market is the upgrade if the market's requests wait too long.
/// </summary>
internal sealed class MarketService(IOptions<GameOptions> options, IItemManager items, IWorld world, TimeProvider time,
    ILogger<MarketService> logger, ICommandManager? commands = null, SimulationThread? simulation = null)
{
    private MarketOptions Settings => options.Value.Market;

    /// <summary>Most box rows one <c>/market_collect</c> takes: each is a unit of its own</summary>
    internal const int CollectBatch = 20;

    /// <summary>
    /// The one question for acting (listing, withdrawing, buying, collecting): why not now, or null. It is asked when the request arrives
    /// and again on the tick after the hold, because the world moved during the wait. Looking (searching) asks a shorter one.
    /// </summary>
    internal Text? WhyNot(PlayerEntity p)
    {
        if (p.IsGone) return Texts.Market.Window;
        if (p.Dead) return Texts.Market.Dead;
        if (p.InDuel) return Texts.Market.Duel;
        if (p.MsSinceLastHit < Settings.FightSeconds * 1000L) return Texts.Market.Fight;
        if (p.Trade is not null || p.Shop is not null || p.OwnShop is not null || p.Visiting is not null || p.Storage.IsActive ||
            p.PendingTrades != 0)
        {
            return Texts.Market.Window;
        }

        return null;
    }

    /// <summary>On true, <paramref name="scope"/> belongs to the caller (one scope per request, see <c>CreateMarketScope</c>)</summary>
    private bool Gate(PlayerEntity p, out IMarketRepository repo, out Guid account, out IServiceScope? scope, bool paced = true)
    {
        (repo, account, scope) = (null!, default, null);
        var o = Settings;
        if (!o.Enabled || p.WriteBehind is null || p.Connection.AccountId is not { } id)
        {
            p.SendText(Texts.Market.Closed);
            return false;
        }

        if (p.Player.Level < o.MinLevel) p.SendText(Texts.Market.Level, o.MinLevel);
        else if (p.MarketBusy) p.SendText(Texts.Market.Busy);
        else if (WhyNot(p) is { } why) p.SendText(why);
        else if (paced && !AttemptPaced(p, o)) p.SendText(Texts.Market.Slow); // looking at the box or the sales does not count, acting does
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
    private async Task<bool?> SellerBlockedAsync(IServiceScope scope, Guid seller)
    {
        try
        {
            var service = scope.ServiceProvider.GetRequiredService<ISanctionService>();
            var blocked = await service.BlockedAmongAsync([seller]).WaitAsync(TimeSpan.FromSeconds(Math.Max(1, Settings.SanctionWaitSeconds)));
            return blocked.Count > 0;
        }
        catch (Exception e) when (e is not OperationCanceledException || e is TaskCanceledException)
        {
            logger.LogError(e, "The sanctions service did not answer for market seller {Seller}; the purchase is refused for now", seller);
            return null;
        }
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
            p.SendText(Texts.Market.Days);
            return;
        }

        if (price < o.MinPrice || price > o.MaxPrice)
        {
            p.SendText(Texts.Market.Price, o.MinPrice, o.MaxPrice);
            return;
        }

        if (Sellable(p, cell) is not { } item || ProtoRefuses(p, item))
        {
            p.SendText(Texts.Market.Item);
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
            p.SendText(Texts.Market.NoYang);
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
                WhyNot(p) is not null)
            {
                p.SendText(Texts.Market.Item);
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
                    p.SendText(Texts.Market.Closed);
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
            p.SendText(Texts.Market.Listed, name, price, hours);
            p.SendText(Texts.Market.Fee, fee, price - FeeOf(price, o.SaleFeePercent));
            await CountListingAsync(p, account); // only a listing that was written counts for the day
            await WarnLowListingAsync(repo, row, price, account);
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

    /// <summary>Anti flags, and a running clock (a timed item never goes to a market)</summary>
    private bool ProtoRefuses(PlayerEntity p, ItemInstance item)
    {
        if (items.GetItem(item.ItemId) is not { } proto) return true;
        if ((proto.AntiFlags & (uint)(EAntiFlags.GIVE | EAntiFlags.MYSHOP)) != 0) return true;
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
            p.SendText(Texts.Market.TooMany, o.MaxListings);
            return false;
        }

        if (things >= o.MaxTogether)
        {
            p.SendText(Texts.Market.Full, o.MaxTogether);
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
                p.SendText(Texts.Market.Day);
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
            var listing = await repo.TryHoldAsync(number, holder, MarketHoldKind.Withdraw, account, o.HoldSeconds);
            if (listing is null)
            {
                p.SendText(Texts.Market.NotYours);
                return;
            }

            var now = await repo.NowAsync();
            if (WhyNot(p) is { } why)
            {
                p.SendText(why);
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
                    p.WriteBehind.SealMarketListing(p.Player.Id, listing, holder, WriteBehindQueue.MarketSeal.Box, account,
                        MarketBoxReason.Withdrawn, p.Session);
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
                    p.SendText(e is StorageConflictException ? Texts.Market.NotYours : Texts.Market.Closed);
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
            p.SendText(placed ? Texts.Market.Withdrawn : Texts.Market.WithdrawnToBox, NameOf(listing.Vnum));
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
    private static void GiveBack(PlayerEntity p, Guid account, long amount) => CreditYang(p, account, amount);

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
    private async Task<bool> CollectYangAsync(PlayerEntity p, IMarketRepository repo, Guid account)
    {
        var o = Settings;
        var balance = await repo.BalanceAsync(account);
        var take = Math.Min(balance, YangLimit.Max - 1 - (long)p.Player.Gold);
        if (take <= 0) return false;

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
            if (WhyNot(p) is not null || room < take || time.GetElapsedTime(started).TotalSeconds > o.HoldSeconds * 2.0 / 3.0)
            {
                p.SendText(Texts.Market.Window);
                return false;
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
                    p.SendText(e is StorageConflictException ? Texts.Market.TooLate : Texts.Market.Closed);
                }
                else
                {
                    unknown = true;
                }

                return false;
            }
        }
        finally
        {
            if (yangOpen) p.EndYang(unknown);
            if (!sealedIt) await ReturnTakeAsync(repo, row.Id);
        }

        p.SendPoints();
        p.SendText(Texts.Market.YangCollected, take);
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
        var cache = world.GetPlayers().OfType<PlayerEntity>().Select(x => x.SharedCache).FirstOrDefault(x => x is not null);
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
            if (things > 0 || yang > 0) p.SendText(Texts.Market.Arrived, things, yang);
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
            p.SendText(Texts.Market.Gone);
            return;
        }

        if (p.Player.Gold < price)
        {
            p.SendText(Texts.Market.NoYang);
            return;
        }

        p.MarketBusy = true;
        var holder = Guid.NewGuid();
        var done = false;
        try
        {
            if ((await repo.BalanceInfoAsync(account)).Frozen)
            {
                p.SendText(Texts.Market.Closed);
                return;
            }

            var (_, things) = await repo.CountAsync(account);
            var holds = await repo.OpenHoldsAsync(account);
            if (holds >= o.MaxHoldsOpen)
            {
                p.SendText(Texts.Market.Window);
                return;
            }

            // from the database: the cache only makes it faster, and a lost cache cannot reset what guards the money
            var sales = await repo.SalesSinceAsync(account, DayStartUtc());
            if (sales.Purchases + holds >= o.PurchasesPerDay)
            {
                p.SendText(Texts.Market.Day);
                return;
            }

            // a hold that is open counts as a purchase for the yang too: holds cannot start many purchases that are not counted yet
            if (sales.Yang + await repo.OpenHoldYangAsync(account) + price > o.MaxYangPerDay)
            {
                p.SendText(Texts.Market.MoneyDay);
                return;
            }

            if (sales.LastPurchase is { } lastBuy && (await repo.NowAsync() - lastBuy).TotalSeconds < o.PurchaseWaitSeconds)
            {
                p.SendText(Texts.Market.Slow);
                return;
            }

            // the claim first: nothing is changed before its answer
            var started = time.GetTimestamp();
            var listing = await repo.TryHoldAsync(number, holder, MarketHoldKind.Buy, account, o.HoldSeconds, price);
            if (listing is null)
            {
                p.SendText(Texts.Market.Gone);
                return;
            }

            // a seller under a ban or a suspension does not sell while it runs
            // the answer is the one of a plain lost race: nobody can find out who is banned by trying
            if (await SellerBlockedAsync(scope!, listing.SellerAccountId) is not { } blocked)
            {
                p.SendText(Texts.Market.Later); // the auth server did not answer: the hold goes, nothing was changed
                return;
            }

            if (blocked)
            {
                p.SendText(Texts.Market.Gone);
                return;
            }

            // the wait took time: everything again, with no await up to the unit; and a third of the hold must be left
            if (time.GetElapsedTime(started).TotalSeconds > o.HoldSeconds * 2.0 / 3.0 || p.Player.Gold < price || WhyNot(p) is not null)
            {
                p.SendText(p.Player.Gold < price ? Texts.Market.NoYang : WhyNot(p) ?? Texts.Market.Window);
                return;
            }

            var item = listing.ToItem();
            var placed = ((Inventory)p.Inventory).TryPlaceFirstFree(item);
            if (!placed && things >= o.MaxTogether)
            {
                p.SendText(Texts.Market.Full, o.MaxTogether);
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
                    p.WriteBehind.SealMarketListing(p.Player.Id, listing, holder, WriteBehindQueue.MarketSeal.Box, account,
                        MarketBoxReason.Bought, p.Session);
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
                    p.SendText(e is StorageConflictException ? Texts.Market.TooLate : Texts.Market.Closed);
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
            if (placed) p.SendText(Texts.Market.Bought, name, price);
            else p.SendText(Texts.Market.BoughtBox, name);
            if (placed) await p.ForgetCachedItemAsync(item);
            await TellTheSellerAsync(repo, listing, price);
            await WarnTheStaffAsync(repo, listing, price, account);
        }
        finally
        {
            p.MarketBusy = false;
            if (!done) await ReleaseAsync(repo, number, holder);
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
            if (rows.Count == 0) p.SendText(Texts.Market.Nothing);
            foreach (var row in rows)
            {
                var left = Math.Max(0, (int)Math.Ceiling((row.EndsAt - now).TotalHours));
                p.SendText(Texts.Market.SaleLine, $"#{row.Number} {NameOf(row.Vnum)} x{row.Count}", row.Price, left);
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
            if (yang > 0) p.SendText(Texts.Market.BoxYang, yang);
            if (rows.Count == 0 && yang == 0) p.SendText(Texts.Market.NothingToCollect);
            foreach (var row in rows) p.SendText(Texts.Market.BoxLine, $"#{row.Number} {NameOf(row.Vnum)} x{row.Count}");
        }
        finally
        {
            p.MarketBusy = false;
        }
    }

    // ---- collecting

    public async Task CollectAsync(PlayerEntity p)
    {
        if (!Gate(p, out var repo, out var account, out var scope)) return;
        using var _ = scope;
        var o = Settings;
        if (!Paced(p, o)) return;
        if (await HeldAsync(p, repo, account)) return;
        p.MarketBusy = true;
        try
        {
            var yang = await CollectYangAsync(p, repo, account);
            var rows = await repo.BoxAsync(account);
            if (rows.Count == 0)
            {
                if (!yang) p.SendText(Texts.Market.NothingToCollect);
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
            var listing = await repo.TryHoldAsync(number, holder, MarketHoldKind.Collect, account, o.HoldSeconds);
            if (listing is null) return true; // another character of the account was first: nothing here for this one

            var item = listing.ToItem();
            if (p.IsGone || p.Dead || !((Inventory)p.Inventory).TryPlaceFirstFree(item))
            {
                p.SendText(Texts.Market.Space);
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
                    p.SendText(e is StorageConflictException ? Texts.Market.NothingToCollect : Texts.Market.Closed);
                }

                return e is StorageConflictException;
            }
            finally
            {
                p.Bag.Unmark(item);
            }

            p.SendItem(item);
            p.SendText(Texts.Market.Collected, NameOf(listing.Vnum));
            await p.ForgetCachedItemAsync(item);
            return true;
        }
        finally
        {
            if (!done) await ReleaseAsync(repo, number, holder);
        }
    }
}
