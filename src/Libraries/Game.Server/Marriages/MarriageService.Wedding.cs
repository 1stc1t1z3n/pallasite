using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Pallasite.API;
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
/// The wedding ceremony (docs/design/marriage.md, part M8). A ceremony is one copy of the wedding map, open for at most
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

        /// <summary>The wedding was ended at the Planner: everybody goes then</summary>
        public DateTime? CloseAt { get; set; }

        /// <summary>Who is on the way, and when each goes</summary>
        public Dictionary<uint, DateTime> Leaving { get; } = [];
    }

    private readonly Dictionary<long, Wedding> _weddings = [];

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
            await SettleAsync(asker); // its copy is gone: the engagement is annulled and what is owed is paid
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
        if (player.Marriage?.RowId != wedding.RowId || player.Dead || player.CopyPlace is not null || player.CurrentQuest is not null ||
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

    /// <summary>Every tick while a ceremony is open: who goes in, and which ceremonies end</summary>
    internal void UpdateWeddings()
    {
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

            if (wedding.Copy.Closing || now >= wedding.Until || wedding.CloseAt <= now) End(wedding);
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
        wedding.Copy.Closing = true;
    }

    /// <summary>
    /// What is left of a ceremony for this character: a pair whose ceremony is over, or lost with its copy, is annulled, and what a lost ceremony owes him
    /// is paid. What cannot be done now (busy, a full bag) is done the next time: at his login or at the Old Lady. Never throws. On the tick
    /// </summary>
    public async Task SettleAsync(PlayerEntity player)
    {
        ArgumentNullException.ThrowIfNull(player);
        try
        {
            // the copy lives on the process that holds the wedding map: another one only trusts the time of the row
            if (player.Marriage is { State: MarriageState.Engaged, CeremonyUntil: { } until } view && !_weddings.ContainsKey(view.RowId) &&
                (until <= Now || WeddingSite is not null))
            {
                await AnnulAsync(player, view);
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

        foreach (var row in owed)
        {
            if (player.LeftTheGame) return;
            var part = new PlayerEntity.PairPart([], Gain: (uint)Math.Clamp(row.Yang, 0, uint.MaxValue));
            if (row.Ring)
            {
                // only for a character with no pair, whose Wedding Ring is in the bag: otherwise the row waits
                if (player.Marriage is not null || player.RingOf(Options.WeddingRing) is not { } wedding ||
                    services.GetRequiredService<IItemManager>().GetItem(Options.EngagementRing) is not { } proto) continue;
                part = part with { Items = [services.GetRequiredService<IItemManager>().CreateItem(proto, 1)], Spend = wedding };
            }

            var outcome = await PlayerEntity.PairUnitAsync(player, part, null, default, PairChangeKind.Claim, Now, id, row.Id);
            if (outcome == PlayerEntity.PairOutcome.Done) player.SendText(row.Ring ? Texts.Marriage.RingBack : Texts.Marriage.YangBack);
            else if (outcome == PlayerEntity.PairOutcome.NoSpace) player.SendText(Texts.Marriage.NoRoomForRefund);
        }
    }
}
