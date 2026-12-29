using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Pallasite.Core.Event;
using Pallasite.Game.Extensions;
using Pallasite.API.Game.World;
using Pallasite.Game.Persistence;
using Pallasite.Game.Persistence.Entities;
using Pallasite.Game.Services;
using Pallasite.API;
using Pallasite.Core.Utils;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.Marriages;

/// <summary>
/// The pairs of the characters in the game (docs/design/marriage.md, part M2). A player who enters gets his <see cref="MarriageView"/> (read off the tick,
/// set on it); one who leaves loses it. The partner is found by character id in the world of this process, never by a stored player object.
/// </summary>
internal sealed partial class MarriageService(ILogger<MarriageService> logger, IServiceScopeFactory scopes, IWorld world, TimeProvider time,
    IOptions<GameOptions> gameOptions, EventSystem events, IServiceProvider services, SimulationThread? simulation = null)
{
    /// <summary>The Old Ladies that are serving a couple now (by the vid of the NPC), with the asker's character id. Only the tick reads and writes it</summary>
    private readonly Dictionary<uint, uint> _serving = [];

    public MarriageOptions Options => gameOptions.Value.Marriage;

    /// <summary>A couple takes the NPC (false: she serves another)</summary>
    public bool TryServe(uint npcVid, uint askerId) => _serving.TryAdd(npcVid, askerId);

    /// <summary>The couple is done with the NPC (only its own asker frees her)</summary>
    public void Release(uint npcVid, uint askerId)
    {
        if (_serving.TryGetValue(npcVid, out var by) && by == askerId) _serving.Remove(npcVid);
    }

    public bool IsServing(uint npcVid) => _serving.ContainsKey(npcVid);

    /// <summary>When each character was last asked at an Old Lady: only the tick reads and writes it</summary>
    private readonly Dictionary<uint, DateTime> _askedAt = [];

    /// <summary>A question may go to this character now, and it is noted as asked. False: he was asked less than <see cref="MarriageOptions.AskPauseSeconds"/> ago</summary>
    public bool TryNoteAsk(uint characterId)
    {
        var (now, pause) = (Now, TimeSpan.FromSeconds(Options.AskPauseSeconds));
        if (_askedAt.Count > 256) // only those still inside the pause matter
        {
            foreach (var old in _askedAt.Where(x => now - x.Value >= pause).Select(x => x.Key).ToList()) _askedAt.Remove(old);
        }

        if (_askedAt.TryGetValue(characterId, out var last) && now - last < pause) return false;
        _askedAt[characterId] = now;
        return true;
    }

    /// <summary>The player of this name in the game on this process, or none (a player of another process is not here: nothing is spent for him)</summary>
    public PlayerEntity? Find(string name) => string.IsNullOrWhiteSpace(name) ? null : world.GetPlayer(name.Trim()) is PlayerEntity { StaffWatching: false } found ? found : null;

    /// <summary>The clock of every step of a pair: the service's, so a test can move it</summary>
    internal DateTime Now => time.GetUtcNow().UtcDateTime;

    /// <summary>
    /// Asks the partner, in his own dialog, with the time of <see cref="MarriageOptions.AnswerSeconds"/>. True only for a yes; his window is closed
    /// whatever the end. A partner who leaves, dies or is gone is a no
    /// </summary>
    public async Task<bool> AskAsync(PlayerEntity partner, string question, string yes, string no)
    {
        ArgumentNullException.ThrowIfNull(partner);
        if (partner.GetQuestInstance<Quest.InternalQuest>() is not { } quest) return false;
        long timer = 0;
        timer = events.EnqueueEvent(() =>
        {
            if (timer == 0) return TimeSpan.Zero;
            timer = 0;
            quest.CloseAsk(); // time is up: the same as no answer
            return TimeSpan.Zero;
        }, TimeSpan.FromSeconds(Options.AnswerSeconds));
        try
        {
            var answer = await quest.AskAsync([question], yes, no);
            if (answer is Quest.QuestionAnswer.Yes) quest.EndQuest(); // the question is a dialog: it must not count against the last look
            return answer is Quest.QuestionAnswer.Yes;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
        finally
        {
            if (timer != 0) events.CancelEvent(timer);
            timer = 0;
            quest.CloseAsk();
        }
    }

    /// <summary>Reads the row of the player and sets his view on the tick. Never throws; a player who left meanwhile gets nothing</summary>
    public async Task EnterAsync(IPlayerEntity entered)
    {
        ArgumentNullException.ThrowIfNull(entered);
        if (entered is not PlayerEntity player) return;
        try
        {
            var id = player.Player.Id;
            // a pair that changed (a divorce, an engagement) while he was being read: the read may be from before it, so it is read again (a few times at most)
            var seen = _changes;
            // what a session of this process still has queued for the row (points of a fight, a change of the pair) is committed before the read
            if (player.WriteBehind is { } queue) await queue.FlushAsync();
            var view = await ReadAsync(id);
            for (var again = 0; again < 3 && seen != _changes; again++)
            {
                seen = _changes;
                view = await ReadAsync(id);
            }

            // back on the tick: a player who left meanwhile must not keep the view (nothing would drop it)
            if (player.LeftTheGame) return;
            player.Marriage = view;
            player.MarriageRead = true;
            await SettleAsync(player); // a lost ceremony, or what one still owes him
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            logger.LogError(e, "The pair of player {PlayerId} could not be read; tried again in {Seconds} s", player.Player.Id, ReadAgainAfter.TotalSeconds);
            ReadAgain(player);
        }
    }

    private static readonly TimeSpan ReadAgainAfter = TimeSpan.FromSeconds(10);

    /// <summary>Who has a read waiting: one at a time for each</summary>
    private readonly HashSet<PlayerEntity> _readsWaiting = [];

    /// <summary>After a read that failed: until one succeeds, what depends on the pair stays refused, so it is tried while he is in the game</summary>
    private void ReadAgain(PlayerEntity player)
    {
        if (player.LeftTheGame || !_readsWaiting.Add(player)) return;
        events.EnqueueEvent(() =>
        {
            _readsWaiting.Remove(player);
            if (!player.LeftTheGame) _ = EnterAsync(player);
            return TimeSpan.Zero;
        }, ReadAgainAfter);
    }

    private async Task<MarriageView?> ReadAsync(uint id)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
        var row = await db.Marriages.AsNoTracking().Where(x => x.LowPlayerId == id || x.HighPlayerId == id).FirstOrDefaultAsync();
        if (row is null) return null;
        var partnerId = row.PartnerOf(id);
        var name = await db.Players.AsNoTracking().Where(x => x.Id == partnerId).Select(x => x.Name).FirstOrDefaultAsync() ?? "";
        return new MarriageView(row.Id, partnerId, name, row.State, row.EngagedAt, row.FightUnits)
        { FightDay = row.FightDay, FightDayUnits = row.FightDayUnits, CeremonyUntil = row.CeremonyUntil, MarriedAt = row.MarriedAt };
    }

    /// <summary>Counts the pairs that were made or ended on this process (on the tick): a read that began before one may be from before it</summary>
    private int _changes;

    /// <summary>A pair was made or ended: the reads that are under way read again</summary>
    public void NotePairChanged() => _changes++;

    /// <summary>A character was deleted (his row went with him): the ones online who had him as their partner lose the pair. On the tick only</summary>
    public void PartnerDeleted(uint deletedId)
    {
        simulation?.AssertTick();
        NotePairChanged();
        foreach (var other in world.GetPlayers())
        {
            if (other is not PlayerEntity { Marriage: { } view } online || view.PartnerId != deletedId) continue;
            online.Marriage = null;
            CloseWedding(view.RowId); // a hall of theirs closes
            _ = SettleAsync(online); // and what that owes him is paid
        }
    }

    /// <summary>He leaves the game: his view goes</summary>
    public static void Leave(IPlayerEntity left)
    {
        ArgumentNullException.ThrowIfNull(left);
        if (left is PlayerEntity player) (player.Marriage, player.MarriageRead) = (null, false);
    }

    /// <summary>The partner of the player when he is in the game on this process; null otherwise</summary>
    public PlayerEntity? OnlinePartnerOf(PlayerEntity player)
    {
        ArgumentNullException.ThrowIfNull(player);
        return player.Marriage is { } view ? OnlinePartnerOf(view.PartnerId) : null;
    }

    /// <summary>A character of this process by id (the partner of a divorce alone, who may be somewhere else), or none</summary>
    public PlayerEntity? OnlinePartnerOf(uint playerId) => world.GetPlayerByPid(playerId) is PlayerEntity { StaffWatching: false } online ? online : null;

    /// <summary>
    /// What the partner's items and the fighting points ask: in the game on the same map; with <see cref="MarriageOptions.LoveSideBySide"/>, also within the
    /// distance at which a party shares experience
    /// </summary>
    private bool Beside(PlayerEntity player, PlayerEntity? partner) =>
        partner is { LeftTheGame: false, Invisible: false, Map: { } map } && !player.Invisible && ReferenceEquals(map, player.Map) && // who watches is apart, as the heart says
        (!Options.LoveSideBySide || MathUtils.DistanceApprox(partner.PositionX - player.PositionX, partner.PositionY - player.PositionY) < PartyExperience.Range);

    /// <summary>The love points of the player now; 0 when he has no pair</summary>
    public int PointsOf(PlayerEntity player)
    {
        ArgumentNullException.ThrowIfNull(player);
        return player.Marriage?.Points(Now, FeatherCounts(player, OnlinePartnerOf(player)), Options) ?? 0;
    }

    /// <summary>The Feather of Lovers counts while both are in the game and one of the two wears it</summary>
    private static bool FeatherCounts(PlayerEntity player, PlayerEntity? partner) =>
        partner is { LeftTheGame: false } && (((IHasSpecialGains)player).SpecialGains.LoveFeather || ((IHasSpecialGains)partner).SpecialGains.LoveFeather);

    /// <summary>
    /// What the lovers' items give this player now: only when married. His own worn items always count; the partner's while both are on the same map. On the tick
    /// </summary>
    internal LoverBonus BonusOf(PlayerEntity player)
    {
        if (player.Marriage is not { State: MarriageState.Married } view) return default;
        var partner = OnlinePartnerOf(player);
        var worn = ((IHasSpecialGains)player).SpecialGains.LoverItems;
        if (Beside(player, partner)) worn |= ((IHasSpecialGains)partner!).SpecialGains.LoverItems;
        return worn == 0 ? default : Options.Tiers.At(worn, MarriageRules.Step(view.Points(Now, FeatherCounts(player, partner), Options)));
    }

    /// <summary>
    /// One of a pair gained monster experience: with the partner on the same map (or as the side-by-side options ask) the pair
    /// gains love points from it, within the daily limit, and the row is queued to be saved. Both views are set, so whichever stays in the game holds the newest numbers. On the tick
    /// </summary>
    internal void Fought(PlayerEntity player, long experience, int level)
    {
        if (experience <= 0 || player.Marriage is not { } view || OnlinePartnerOf(player) is not { } partner || !Beside(player, partner) ||
            !partner.FoughtMonsterWithin(Options.LovePartnerActiveSeconds)) return;
        var other = partner.Marriage is { } theirs && theirs.RowId == view.RowId ? theirs : null;
        var (units, day, dayUnits) = (view.FightUnits, view.FightDay, view.FightDayUnits);
        if (other is not null)
        {
            // one of the two may have been read before the last save of the other landed: the larger numbers are the true ones
            units = Math.Max(units, other.FightUnits);
            if (other.FightDay > day) (day, dayUnits) = (other.FightDay, other.FightDayUnits);
            else if (other.FightDay == day) dayUnits = Math.Max(dayUnits, other.FightDayUnits);
        }

        var next = MarriageRules.Fight(units, day, dayUnits, experience, level, FeatherCounts(player, partner),
            DateOnly.FromDateTime(Now).DayNumber, Options.LoveFightPointsPerDay, Options.LoveExperienceFactor);
        var gained = next.Units != units;
        (view.FightUnits, view.FightDay, view.FightDayUnits) = next;
        if (other is not null) (other.FightUnits, other.FightDay, other.FightDayUnits) = next;

        if (gained) player.WriteBehind?.SavePairPoints(view.RowId, next.Units, next.Day, next.DayUnits);
    }

    /// <summary>Whether any character of the account is engaged or married: the one question the change of kingdom asks (there is no such change yet)</summary>
    public async Task<bool> AccountIsPairedAsync(Guid accountId, CancellationToken token = default)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
        var ids = db.Players.Where(x => x.AccountId == accountId).Select(x => x.Id);
        return await db.Marriages.AnyAsync(x => ids.Contains(x.LowPlayerId) || ids.Contains(x.HighPlayerId), token);
    }
}
