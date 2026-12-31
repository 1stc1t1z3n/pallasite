using Pallasite.API.Core.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Pallasite.API;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Game.World;
using Pallasite.Game.Extensions;
using Pallasite.Game.Persistence;
using Pallasite.Game.Persistence.Entities;
using Pallasite.Game.PlayerUtils;
using Pallasite.Game.Services;
using Pallasite.Game.World;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.Marriages;

/// <summary>
/// The wedding ceremony (docs/design/social/marriage.md, part M8). A ceremony is one copy of the wedding map, open for at most
/// <see cref="MarriageOptions.CeremonySeconds"/>, held in memory on the process that made it: only the pair's row (<c>CeremonyUntil</c>) is saved. So a
/// row with a ceremony and no copy (a restart, an hour that ended with nobody there) is annulled when one of the two is next seen
/// (<see cref="SettleAsync"/>), with what is owed to each written in the same unit. Only the tick reads and writes this.
/// </summary>
internal sealed partial class MarriageService
{
    private static readonly TimeSpan DepartAfter = TimeSpan.FromSeconds(5), LeaveAfter = TimeSpan.FromSeconds(5);

    /// <summary>A ceremony that is open</summary>
    internal sealed class Wedding(uint rowId, uint first, uint second, Map copy, DateTime until)
    {
        public uint RowId { get; } = rowId;
        public uint First { get; } = first;
        public uint Second { get; } = second;
        public Map Copy { get; } = copy;
        public DateTime Until { get; } = until;
        public MonsterEntity? Planner { get; set; }

        /// <summary>The vows were said in this hall</summary>
        public bool Married { get; set; }

        /// <summary>The guests who were in the hall at the vows: each gets the gift once, when the wedding ends</summary>
        public List<uint> Witnesses { get; } = [];

        /// <summary>Since when nobody is in the hall nor on the way; null while somebody is</summary>
        public DateTime? EmptySince { get; set; }

        /// <summary>The wedding was ended at the Planner: everybody goes then</summary>
        public DateTime? CloseAt { get; set; }

        /// <summary>Who is on the way, and when each goes</summary>
        public Dictionary<uint, DateTime> Leaving { get; } = [];
    }

    private readonly Dictionary<long, Wedding> _weddings = [];

    /// <summary>Pairs whose hall stood empty: their row still has to lose its time (no refund), by the next of the two who is seen</summary>
    private readonly HashSet<uint> _vacated = [];

    /// <summary>Until when a pair that left its hall empty may not open another</summary>
    private readonly Dictionary<uint, DateTime> _paused = [];

    internal Wedding? WeddingOf(uint rowId) => _weddings.GetValueOrDefault(rowId);

    /// <summary>The wedding map, when this process holds it and the points of the options are on it; otherwise weddings are closed here</summary>
    internal Map? WeddingSite
    {
        get
        {
            var o = Options;
            if (!o.IsOpen || o.WeddingMap.Length == 0 || world is not World.World real || real.GetMapByName(o.WeddingMap) is not Map map) return null;
            foreach (var spot in new[] { o.WeddingEntryFirst, o.WeddingEntrySecond, o.PlannerSpot })
            {
                var (x, y) = At(map, spot);
                if (map.IsPositionInside(x, y)) continue;
                logger.LogError("Game:Marriage: the point {X},{Y} is not on the wedding map {Map}: weddings are closed", spot.X, spot.Y, o.WeddingMap);
                return null;
            }

            return map;
        }
    }

    private static (int X, int Y) At(Map map, MapSpot spot) => Dungeons.DungeonManager.Corner(map, spot.X, spot.Y);

    /// <summary>
    /// The one who talks to the Old Lady goes to the wedding: the ceremony that is open, or a new one when the two are there. On the tick
    /// </summary>
    public async Task GoToWeddingAsync(PlayerEntity asker, uint npcVid)
    {
        ArgumentNullException.ThrowIfNull(asker);
        if (asker.Marriage is not { } view) return;
        if (_weddings.TryGetValue(view.RowId, out var open))
        {
            Schedule(open, asker);
            return;
        }

        if (view.State != MarriageState.Engaged) return;
        if (WeddingSite is null)
        {
            asker.SendText(Texts.Marriage.WeddingsClosed);
            return;
        }

        if (view.CeremonyUntil is not null)
        {
            await SettleAsync(asker); // no hall here: annulled once its time is over, or freed if it stood empty
            if (asker.Marriage?.CeremonyUntil is not null) asker.SendText(Texts.Marriage.StillBooked);
            return;
        }

        if (OnlinePartnerOf(asker) is not { LeftTheGame: false } partner || partner.Marriage?.RowId != view.RowId)
        {
            asker.SendText(Texts.Marriage.NotHere, view.PartnerName);
            return;
        }

        var verdict = MarriageRules.Marry(view.ToRow(asker.Player.Id), asker.AsSpouse(Options, npcVid, ownDialog: false), partner.AsSpouse(Options, npcVid, ownDialog: false));
        if (!verdict.Allowed)
        {
            var name = verdict.ThePartner ? partner.Player.Name : asker.Player.Name;
            asker.SendText(Texts.Marriage.NotReady, name);
            partner.SendText(Texts.Marriage.NotReady, name);
            return;
        }

        await StartWeddingAsync(asker, partner);
    }

    /// <summary>
    /// A new ceremony for two engaged characters the caller just looked at: the copy is taken first (none free: nothing is written), then the row gets its
    /// time, in one unit that only an engaged row with no ceremony takes. On the tick
    /// </summary>
    public async Task StartWeddingAsync(PlayerEntity asker, PlayerEntity partner)
    {
        ArgumentNullException.ThrowIfNull(asker);
        ArgumentNullException.ThrowIfNull(partner);
        if (asker.Marriage is not { State: MarriageState.Engaged, CeremonyUntil: null } view || partner.Marriage?.RowId != view.RowId ||
            _weddings.ContainsKey(view.RowId) || WeddingSite is not { } site || world is not World.World real) return;
        if (_paused.TryGetValue(view.RowId, out var pausedUntil))
        {
            if (Now < pausedUntil)
            {
                asker.SendText(Texts.Marriage.HallPause);
                partner.SendText(Texts.Marriage.HallPause);
                return;
            }

            _paused.Remove(view.RowId);
        }

        if (real.MakeCopy(site.Name, weddingCap: Options.MaxWeddings) is not { } copy)
        {
            asker.SendText(Texts.Marriage.NoHall);
            partner.SendText(Texts.Marriage.NoHall);
            return;
        }

        var now = Now;
        var wedding = new Wedding(view.RowId, asker.Player.Id, partner.Player.Id, copy, now.AddSeconds(Options.CeremonySeconds));
        copy.IdleLimit = TimeSpan.FromSeconds(Options.CeremonySeconds + 60.0); // nobody inside does not close it: its own time does
        _weddings.Add(view.RowId, wedding); // before the write: a read of the row meanwhile finds its ceremony
        var outcome = await PlayerEntity.PairUnitAsync(asker, default, partner, default, PairChangeKind.Ceremony, wedding.Until);
        if (outcome != PlayerEntity.PairOutcome.Done)
        {
            copy.Closing = true;
            _weddings.Remove(view.RowId);
            if (outcome == PlayerEntity.PairOutcome.Unknown) return;
            asker.SendText(Texts.Marriage.NotDone);
            partner.SendText(Texts.Marriage.NotDone);
            if (outcome != PlayerEntity.PairOutcome.Refused) return;
            await EnterAsync(asker); // the row moved or is gone: each reads again, and is paid what is owed
            await EnterAsync(partner);
            return;
        }

        NotePairChanged();
        foreach (var p in new[] { asker, partner })
        {
            if (p.Marriage is { } v && v.RowId == wedding.RowId) v.CeremonyUntil = wedding.Until;
        }

        SpawnPlanner(wedding);
        Schedule(wedding, asker);
        Schedule(wedding, partner);
    }

    /// <summary>The weddings a guest may go to, as the Old Lady lists them: those with both of the two in the game</summary>
    internal List<(Wedding Wedding, string Couple)> OpenWeddings(PlayerEntity asker)
    {
        var list = new List<(Wedding, string)>();
        foreach (var wedding in _weddings.Values)
        {
            if (wedding.First == asker.Player.Id || wedding.Second == asker.Player.Id || wedding.Copy.Closing || wedding.CloseAt is not null) continue;
            if (world.GetPlayerByPid(wedding.First) is { } first && world.GetPlayerByPid(wedding.Second) is { } second &&
                (first is PlayerEntity { WarWatching: true } || !first.IsHiddenFrom(asker)) && (second is PlayerEntity { WarWatching: true } || !second.IsHiddenFrom(asker))) list.Add((wedding, $"{first.Name} & {second.Name}"));
        }

        return list;
    }

    /// <summary>A guest goes to a wedding: anybody who is not engaged, with no invitation, price, level or kingdom asked. On the tick</summary>
    internal void Attend(PlayerEntity guest, Wedding wedding)
    {
        if (guest.Marriage is { State: MarriageState.Engaged }) return;
        var id = guest.Player.Id;
        if (_weddings.GetValueOrDefault(wedding.RowId) != wedding || wedding.Copy.Closing || wedding.CloseAt is not null || guest.Map == wedding.Copy || wedding.Leaving.ContainsKey(id)) return;
        if (wedding.Copy.PlayerCount + wedding.Leaving.Count >= Options.MaxGuests + 2)
        {
            guest.SendText(Texts.Marriage.HallFull);
            return;
        }

        wedding.Leaving[id] = Now + DepartAfter;
        guest.SendText(Texts.Marriage.ToWedding);
    }

    /// <summary>The vows were said: who is inside now is owed the gift at the end</summary>
    internal void SayVows(Wedding wedding)
    {
        wedding.Married = true;
        foreach (var player in world.GetPlayers())
        {
            if (player is PlayerEntity guest && guest.Map == wedding.Copy && guest.Player.Id != wedding.First && guest.Player.Id != wedding.Second)
                wedding.Witnesses.Add(guest.Player.Id);
        }
    }

    /// <summary>How long a gift waits for a guest who is busy (our choice)</summary>
    private static readonly TimeSpan GiftWaits = TimeSpan.FromSeconds(60);

    /// <summary>The guests who were busy when their wedding ended, and until when each gift waits</summary>
    private readonly List<(uint Guest, DateTime Until)> _gifts = [];

    /// <summary>A gift waits: the world goes on calling <see cref="UpdateWeddings"/> with no hall open</summary>
    internal bool GiftsWait => _gifts.Count > 0;

    // as every reward: not in the middle of a warp, another reward, a sale or a trade's write
    private static bool BusyForAGift(PlayerEntity guest) => !guest.CanReceiveReward || guest.RewardPending || guest.YangBusy;

    private void GiveWaitingGifts()
    {
        for (var i = _gifts.Count - 1; i >= 0; i--)
        {
            var (id, until) = _gifts[i];
            var guest = world.GetPlayerByPid(id) as PlayerEntity;
            var here = guest is { LeftTheGame: false } && !BusyForAGift(guest);
            if (!here && Now < until) continue;
            _gifts.RemoveAt(i);
            if (here) _ = GiveGiftAsync(guest!);
        }
    }

    /// <summary>Gives the gift to each witness still in the hall, from the level asked; the list is emptied, so once</summary>
    private void GiveGuestGifts(Wedding wedding)
    {
        // once an account, and no more than the guests a hall takes: the most potions one wedding gives
        var given = new HashSet<Guid>();
        foreach (var id in wedding.Witnesses)
        {
            if (given.Count >= Options.MaxGuests) break;
            if (world.GetPlayerByPid(id) is not PlayerEntity { LeftTheGame: false } guest || guest.Map != wedding.Copy ||
                guest.GetPoint(EPoint.LEVEL) < Options.GuestLevel || Options.GuestGift == 0 || Options.GuestGiftCount == 0) continue;
            if (!given.Add(guest.Player.AccountId)) continue;
            if (!BusyForAGift(guest)) _ = GiveGiftAsync(guest);
            else
            {
                guest.SendText(Texts.Marriage.BusyForGift);
                _gifts.Add((id, Now + GiftWaits));
            }
        }

        wedding.Witnesses.Clear();
    }

    private async Task GiveGiftAsync(PlayerEntity guest)
    {
        try
        {
            var items = services.GetRequiredService<IItemManager>();
            if (items.GetItem(Options.GuestGift) is not { } proto) return;
            using var move = MoveScope.Begin(MoveReason.WeddingGift);
            if (!await PlayerEntity.GiveAsync(guest, items.CreateItem(proto, (byte)Options.GuestGiftCount))) guest.SendText(Texts.Marriage.NoRoomForGift);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            logger.LogError(e, "The guest gift of player {PlayerId} could not be given", guest.Player.Id);
        }
    }

    private void SpawnPlanner(Wedding wedding)
    {
        var (x, y) = At(wedding.Copy, Options.PlannerSpot);
        var planner = new MonsterEntity(services.GetRequiredService<IMonsterManager>(), services.GetRequiredService<IDropProvider>(),
            services.GetRequiredService<IAnimationManager>(), services, wedding.Copy, logger, Options.PlannerNpc, x, y);
        wedding.Copy.SpawnEntity(planner);
        wedding.Planner = planner;
    }

    private void Schedule(Wedding wedding, PlayerEntity player)
    {
        var id = player.Player.Id;
        if ((id != wedding.First && id != wedding.Second) || player.Map == wedding.Copy || wedding.Leaving.ContainsKey(id)) return;
        wedding.Leaving[id] = Now + DepartAfter;
        player.SendText(Texts.Marriage.ToWedding);
    }

    /// <summary>One of the two goes in, if he still can; otherwise he may ask the Old Lady again while the ceremony is open</summary>
    private void Depart(Wedding wedding, uint id)
    {
        if (world is not World.World real || wedding.Copy.Closing || real.GetPlayerByPid(id) is not PlayerEntity { LeftTheGame: false } player) return;
        if (player.RefuseUnreadMarriage()) return; // an engaged guest would pass for a free one
        var couple = id == wedding.First || id == wedding.Second;
        if ((couple ? player.Marriage?.RowId != wedding.RowId : player.Marriage is { State: MarriageState.Engaged }) || player.Dead || player.CopyPlace is not null || player.CurrentQuest is not null ||
            player.WhyNotTravel(afterFight: true) is not null)
        {
            player.SendText(Texts.Marriage.NotReady, player.Player.Name);
            return;
        }

        var spot = At(wedding.Copy, id == wedding.First ? Options.WeddingEntryFirst : Options.WeddingEntrySecond);
        if (real.Enter(id, wedding.Copy, spot, (player.PositionX, player.PositionY)) is null) return;
        player.EnterCopy(spot.X, spot.Y);
        if (player.WarpTo is null) real.RemovePlace(id); // the warp was refused: he stays, and his place goes
    }

    private readonly List<Wedding> _weddingScratch = [];

    /// <summary>Every tick while a ceremony is open or a gift waits: who goes in, which ceremonies end, and the waiting gifts</summary>
    internal void UpdateWeddings()
    {
        if (_gifts.Count > 0) GiveWaitingGifts();
        if (_weddings.Count == 0) return;
        var now = Now;
        _weddingScratch.Clear();
        foreach (var wedding in _weddings.Values) _weddingScratch.Add(wedding);
        foreach (var wedding in _weddingScratch)
        {
            while (Due(wedding, now) is { } id)
            {
                wedding.Leaving.Remove(id);
                Depart(wedding, id);
            }

            if (wedding.Copy.PlayerCount > 0 || wedding.Leaving.Count > 0) wedding.EmptySince = null;
            else wedding.EmptySince ??= now;
            if (wedding.Copy.Closing || now >= wedding.Until || wedding.CloseAt <= now) End(wedding);
            else if (now - wedding.EmptySince >= TimeSpan.FromSeconds(Options.EmptyHallSeconds)) Vacate(wedding);
        }

        _weddingScratch.Clear();

        static uint? Due(Wedding wedding, DateTime now)
        {
            foreach (var (id, at) in wedding.Leaving)
            {
                if (at <= now) return id;
            }

            return null;
        }
    }

    /// <summary>The copy closes (the world sends everybody in it to where he came from); a pair that did not marry is annulled</summary>
    private void End(Wedding wedding)
    {
        GiveGuestGifts(wedding);
        wedding.Copy.Closing = true;
        _weddings.Remove(wedding.RowId);
        // one unit for the pair, from whichever of the two is here; with neither here, the next one seen does it
        foreach (var id in new[] { wedding.First, wedding.Second })
        {
            if (world.GetPlayerByPid(id) is not PlayerEntity { LeftTheGame: false, Marriage: { State: MarriageState.Engaged } view } player || view.RowId != wedding.RowId) continue;
            view.CeremonyUntil = Now; // over, whatever time was left (the copy closed early)
            _ = SettleAsync(player);
            return;
        }
    }

    /// <summary>A hall nobody is in closes: an engaged pair stays engaged and may open another after a pause; nothing is owed</summary>
    private void Vacate(Wedding wedding)
    {
        wedding.Copy.Closing = true;
        _weddings.Remove(wedding.RowId);
        if (wedding.Married) return; // the vows were said: the row holds no time any more

        // noted even with neither of the two here: the next one seen takes the time off the row
        _vacated.Add(wedding.RowId);
        _paused[wedding.RowId] = Now.AddSeconds(Options.EmptyHallPauseSeconds);
        var written = false;
        foreach (var id in new[] { wedding.First, wedding.Second })
        {
            if (world.GetPlayerByPid(id) is not PlayerEntity { LeftTheGame: false, Marriage: { State: MarriageState.Engaged } view } player || view.RowId != wedding.RowId) continue;
            player.SendText(Texts.Marriage.HallEmpty);
            if (written) continue;
            written = true;
            _ = SettleAsync(player);
        }
    }

    private async Task VacateAsync(PlayerEntity player, MarriageView view)
    {
        var outcome = await PlayerEntity.PairUnitAsync(player, default, null, default, PairChangeKind.Vacate, Now, view.PartnerId);
        if (outcome == PlayerEntity.PairOutcome.Refused)
        {
            _vacated.Remove(view.RowId);
            await EnterAsync(player);
            if (player.Marriage is { State: MarriageState.Married }) _paused.Remove(view.RowId); // married meanwhile: no hall to wait for
            return;
        }

        if (outcome != PlayerEntity.PairOutcome.Done) return;
        _vacated.Remove(view.RowId);
        view.CeremonyUntil = null;
        if (OnlinePartnerOf(view.PartnerId)?.Marriage is { } theirs && theirs.RowId == view.RowId) theirs.CeremonyUntil = null;
        NotePairChanged();
    }

    /// <summary>One of the two ended the wedding at the Planner: everybody goes in a few seconds. False: it is ending already</summary>
    public bool TryEndByPlanner(Wedding wedding)
    {
        ArgumentNullException.ThrowIfNull(wedding);
        if (wedding.CloseAt is not null) return false;
        wedding.CloseAt = Now + LeaveAfter;
        return true;
    }

    /// <summary>A pair was ended at a guardian: its ceremony, if one is open, closes</summary>
    public void CloseWedding(uint rowId)
    {
        if (!_weddings.Remove(rowId, out var wedding)) return;
        GiveGuestGifts(wedding);
        wedding.Copy.Closing = true;
    }

    /// <summary>
    /// What is left of a ceremony for this character: a pair whose ceremony is over, or lost with its copy, is annulled, and what a lost ceremony owes him
    /// is paid. What cannot be done now (busy, a full bag) is done the next time: at his login or at the Old Lady. Never throws. On the tick
    /// </summary>
    public async Task SettleAsync(PlayerEntity player)
    {
        ArgumentNullException.ThrowIfNull(player);
        if (!player.MarriageRead) return; // what is owed to one with no pair waits until that is known
        try
        {
            // another process with the wedding map may hold the hall of a row we hold none for: a row is annulled only once its time is over (the
            // process that ends a hall early says so in its own view)
            if (player.Marriage is { State: MarriageState.Engaged, CeremonyUntil: { } until } view && !_weddings.ContainsKey(view.RowId))
            {
                if (_vacated.Contains(view.RowId)) await VacateAsync(player, view);
                else if (until <= Now) await AnnulAsync(player, view);
            }

            await ClaimAsync(player);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            logger.LogError(e, "The ceremony of player {PlayerId} could not be settled", player.Player.Id);
        }
    }

    private async Task AnnulAsync(PlayerEntity player, MarriageView view)
    {
        var outcome = await PlayerEntity.PairUnitAsync(player, default, null, default, PairChangeKind.Annul, Now, view.PartnerId,
            Options.RefundOnLostCeremony ? 1 : 0);
        if (outcome == PlayerEntity.PairOutcome.Refused)
        {
            await EnterAsync(player); // the row is not what was read: read it again
            return;
        }

        if (outcome != PlayerEntity.PairOutcome.Done) return;
        NotePairChanged();
        if (player.Marriage?.RowId == view.RowId) player.Marriage = null;
        player.SendText(Texts.Marriage.WeddingLost);
        if (OnlinePartnerOf(view.PartnerId) is { LeftTheGame: false } partner && partner.Marriage?.RowId == view.RowId)
        {
            partner.Marriage = null;
            partner.SendText(Texts.Marriage.WeddingLost);
            await ClaimAsync(partner);
        }
    }

    /// <summary>Pays the owed rows of the character, one unit each: the row goes in the unit that gives, so it is given once</summary>
    private async Task ClaimAsync(PlayerEntity player)
    {
        var id = player.Player.Id;
        List<MarriageRefund> owed;
        if (player.WriteBehind is { } queue) await queue.FlushAsync();
        await using (var scope = scopes.CreateAsyncScope())
        {
            owed = await scope.ServiceProvider.GetRequiredService<GameDbContext>().MarriageRefunds.AsNoTracking().Where(x => x.PlayerId == id).ToListAsync();
        }

        var waits = false;
        foreach (var row in owed)
        {
            if (player.LeftTheGame) return;
            var dropped = row.FromDeletion && !Options.RefundOnLostCeremony; // the option is off: the row goes, nothing is given
            var part = new PlayerEntity.PairPart([], Gain: dropped ? 0 : (uint)Math.Clamp(row.Yang, 0, uint.MaxValue));
            if (row.Ring && !dropped)
            {
                // only for a character with no pair, whose Wedding Ring is in the bag: otherwise the row waits
                if (player.Marriage is not null || player.RingOf(Options.WeddingRing) is not { } wedding ||
                    services.GetRequiredService<IItemManager>().GetItem(Options.EngagementRing) is not { } proto)
                {
                    waits = true;
                    continue;
                }

                part = part with { Items = [services.GetRequiredService<IItemManager>().CreateItem(proto, 1)], Spend = wedding };
            }

            var outcome = await PlayerEntity.PairUnitAsync(player, part, null, default, PairChangeKind.Claim, Now, id, row.Id);
            if (dropped) continue;
            if (outcome == PlayerEntity.PairOutcome.Done) player.SendText(row.Ring ? Texts.Marriage.RingBack : Texts.Marriage.YangBack);
            else if (outcome is PlayerEntity.PairOutcome.NoSpace or PlayerEntity.PairOutcome.Unavailable) waits = true; // a full bag, too much yang, busy
        }

        if (waits && !player.LeftTheGame) player.SendText(Texts.Marriage.NoRoomForRefund);
    }
}
