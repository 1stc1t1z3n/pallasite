using Microsoft.Extensions.Logging;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.World;
using Pallasite.Core.Utils;
using Pallasite.Game.Quest;
using Pallasite.Game.PlayerUtils;

namespace Pallasite.Game.World.Entities;

// QM-04: the events of this player that its quests listen to. On the tick, like all of the world
public partial class PlayerEntity
{
    /// <summary>Bit per <see cref="QuestEventKind"/>: some quest of this player listens to it. 0 while none does, and then raising costs this one test</summary>
    internal int QuestListens { get; set; }

    /// <summary>The quest drops (QM-05) of all his quests by the monster they fall from: a death looks up its own monster, however many quests he has. Null: none has any</summary>
    private Dictionary<uint, List<Quest.QuestDrop>>? _questDrops;

    /// <summary>His quests are made anew: their drops are named again (<see cref="AddQuestDrops"/>)</summary>
    internal void ForgetQuestDrops() => _questDrops = null;

    /// <summary>The drops this quest named in its <c>Init</c>; the order of the quests is the order of the rolls</summary>
    internal void AddQuestDrops(Quest.Quest quest)
    {
        foreach (var drop in quest.Drops)
        {
            _questDrops ??= [];
            if (!_questDrops.TryGetValue(drop.Monster, out var of)) _questDrops[drop.Monster] = of = [];
            of.Add(drop);
        }
    }

    /// <summary>
    /// QM-05: what the monster that this player owns the kill of drops because of his quests: for each drop of a quest that is active, one roll,
    /// unless he already holds the most he needs. The caller adds them to the ground, owned by him
    /// </summary>
    internal List<ItemInstance>? RollQuestDrops(MonsterEntity monster)
    {
        if (_questDrops is null || !_questDrops.TryGetValue(_questOptions.KindOf(monster.Proto.Id), out var drops) || monster.CalledOrEmpty) return null;
        List<ItemInstance>? found = null;
        foreach (var drop in drops)
        {
            if (drop.Condition is not null && !drop.Condition()) continue;
            var held = Bag.ItemList.CountOf(drop.Item);
#pragma warning disable CA5394 // a game roll, from the server's Random (a seeded one in tests)
            if (held >= drop.Max || monster.Random.NextDouble() * 100 >= drop.Percent) continue;
#pragma warning restore CA5394
            (found ??= []).Add(PlayerUtils.ItemBonuses.New(_itemManager, drop.Item));
        }

        return found;
    }

    /// <summary>QM-12: our client asked for <see cref="Pallasite.API.Packets.Quest.QuestSteps"/> (and so knows them)</summary>
    internal bool QuestStepsAsked { get; set; }

    /// <inheritdoc />
    public bool NoticesAsked => QuestStepsAsked && Connection is IKnowsNewerPackets { KnowsNewerPackets: true };

    /// <summary>The vid of the NPC he gave an item to last: a quest that goes on talking looks at whether he is still near it</summary>
    internal uint GivingTo { get; set; }

    /// <summary>The vid of the NPC he clicked last: the condition of a click event can tell one person of a number from another</summary>
    internal uint ClickedVid { get; set; }

    /// <summary>The vid of the NPC whose talk opened the window of the skill path for this player (0: none). The choice is accepted only while it holds</summary>
    internal uint SkillPathOfferedBy { get; private set; }

    /// <summary>
    /// Opens the window of the skill path at this player's client (notice kind 2) and remembers who asked for it. False when his client did not ask for
    /// notices: the quest then asks in its dialog, as before.
    /// </summary>
    internal bool OfferSkillPath(uint npcVid)
    {
        if ((byte)Player.SkillGroup != 0 || !NoticesAsked) return false;
        SkillPathOfferedBy = npcVid;
        return this.SendNotice(Pallasite.API.Packets.Notice.SkillPathOpen());
    }

    /// <summary>The path may be chosen now: a window was opened by an NPC who is still near, and no path is chosen</summary>
    internal bool MaySetSkillPath() =>
        SkillPathOfferedBy != 0 && (byte)Player.SkillGroup == 0 && Map?.GetEntity(SkillPathOfferedBy) is { } npc && npc.Map == Map &&
        DistanceTo(npc) <= PlayerUtils.SashWindow.MAX_DISTANCE;

    internal void ForgetSkillPathOffer() => SkillPathOfferedBy = 0;


    private (bool In, string Id, int Floor) _dungeonTold;

    /// <summary>
    /// The dungeon notice (0xEF kind 4) to a client that asked: in or out, which dungeon and which floor. Sent when it differs from what he
    /// was told last (entering, a floor, leaving), or always with <paramref name="force"/> (the ask)
    /// </summary>
    internal void TellDungeon(bool force = false)
    {
        if (!NoticesAsked) return;
        var run = SpawnedOn is Map map ? Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetService<Dungeons.DungeonManager>(_scope.ServiceProvider)?.RunOf(map) : null;
        var now = run is null ? (In: false, Id: "", Floor: 0) : (In: true, run.File.Id, run.Floor);
        if (!force && now == _dungeonTold) return;
        _dungeonTold = now;
        this.SendNotice(Pallasite.API.Packets.Notice.Dungeon(now.In, now.Id, now.Floor));
    }

    /// <summary>The ask was answered: a second one does nothing until a login or a warp begins anew (<see cref="SendQuestLetters"/>)</summary>
    internal bool QuestStepsAnswered { get; set; }

    /// <summary>Some quest changed what it asks for in this tick: the tick sends what changed, once</summary>
    internal bool QuestStepsDirty
    {
        get => (_due & Due.QuestSteps) != 0;
        set => _due = value ? _due | Due.QuestSteps : _due & ~Due.QuestSteps;
    }

    /// <summary>How many times a state or a flag of any of his quests changed: the quest arrows work out their person again only when it moves</summary>
    internal int QuestChanges { get; set; }

    /// <summary>
    /// The arrows of the quests are looked at once a second, with the player's expiry check: one that could not be sent (the player was not on a map yet)
    /// is sent, and one over a person changes between his vid and his place as he comes into view or goes. The ticks between cost nothing
    /// </summary>
    private void TickQuestArrows()
    {
        foreach (var quest in Quests.Values)
            if (quest is Quest.Quest q) q.TickArrow();
    }

    /// <summary>The panel is sent everything again (<paramref name="all"/>) or only what changed since the last packet</summary>
    internal void FlushQuestSteps(bool all = false)
    {
        QuestStepsDirty = false;
        foreach (var quest in Quests.Values)
        {
            if (quest is not Quest.Quest q) continue;
            if (all) q.ForgetSteps();
            q.FlushSteps();
        }
    }

    /// <summary>
    /// QM-07: the validated movement came to (<paramref name="x"/>, <paramref name="y"/>): raises <see cref="QuestEventKind.Arrive"/> for each place
    /// of his quests he has just come into, to the quest that owns it only (two quests may use the same number). A place whose condition does not hold counts as not entered.
    /// "Arrived" means the first accepted step inside the circle. A push (<paramref name="pushed"/>) raises nothing by itself, and only moves the mark of the places that
    /// do not count a push (<see cref="QuestArea.NotByPush"/>). Costs one test while no quest waits for a place
    /// </summary>
    internal void CheckQuestAreas(int x, int y, bool pushed = false)
    {
        if ((QuestListens & (1 << (int)QuestEventKind.Arrive)) == 0 || Map is not { } map) return;
        foreach (var quest in Quests.Values)
        {
            if (quest is not Quest.Quest { Areas.Count: > 0 } q) continue;
            foreach (var area in q.Areas)
            {
                if (pushed && !area.NotByPush) continue;
                long dx = x - area.X, dy = y - area.Y;
                var inside = (area.When is null || area.When()) && string.Equals(map.Name, area.Map, StringComparison.Ordinal) && dx * dx + dy * dy <= area.RadiusSquared;
                if (inside == area.Inside) continue;
                area.Inside = inside;
                if (inside && !pushed) (_arrived ??= []).Add((q, area.Id));
            }
        }

        // raised after the walk over the quests: a callback may change them
        if (_arrived is not { Count: > 0 }) return;
        for (var i = 0; i < _arrived.Count; i++) RaiseQuestEvent(new(QuestEventKind.Arrive, _arrived[i].Id), _arrived[i].Quest); // only to the quest that owns the place
        _arrived.Clear();
    }

    private List<(Quest.Quest Quest, uint Id)>? _arrived;

    internal void RaiseQuestEvent(in QuestEventArgs e, Quest.Quest? only = null)
    {
        var bit = 1 << (int)e.Kind;
        if ((QuestListens & bit) == 0) return;
        foreach (var quest in Quests.Values)
        {
            if (quest is not Quest.Quest q || (q.Listens & bit) == 0 || (only is not null && !ReferenceEquals(q, only)) || e.OnlyOwn && q is not Quest.Scripts.ScriptQuest) continue;
            var handlers = q.Events;
            for (var i = 0; i < handlers.Count; i++)
            {
                var handler = handlers[i];
                if (handler.Kind != e.Kind) continue;
                try
                {
                    if (handler.Condition is not null && !handler.Condition(e)) continue;
                    var running = handler.Callback(e);
                    // a Logout callback that waits would write after the save, and what it wrote is lost: it is a fault of the quest, said at once
                    if (e.Kind == QuestEventKind.Logout && !running.IsCompleted)
                        _logger.LogError("Quest {Quest}: its Logout callback did not finish at once; it must not wait, what it does after the save is lost", q.GetType().Name);
                    GameEventManager.RunWithoutWaiting(running, _logger);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _logger.LogError(ex, "Quest event {Kind} failed", e.Kind); // one quest does not stop the others, nor the kill
                }
            }
        }
    }

    /// <summary>
    /// A kill of this player: the kill event for him and for each member of his party on this map, alive and within
    /// <see cref="PartyExperience.Range"/> of the victim, whether they took part or not. Nothing is allocated:
    /// a player alone with no listening quest costs one bit test; in a party the members are read from the player's own list (no lookup, no lock).
    /// </summary>
    /// <param name="victim">What fell</param>
    /// <param name="most">Who did most of the damage; himself when nobody is given</param>
    /// <returns>Whether <paramref name="most"/> was among those told (when he is not, see <see cref="RaiseOwnKillToQuests"/>)</returns>
    internal bool RaiseKillToQuests(Entity victim, PlayerEntity? most = null)
    {
        most ??= this;
        var told = ReferenceEquals(most, this);
        var members = Party?.Members;
        if (members is null)
        {
            if ((QuestListens & (1 << (int)QuestEventKind.Kill)) != 0) RaiseQuestEvent(KillArgs(victim) with { Own = told });
            return told;
        }

        QuestEventArgs? args = null; // made when somebody listens: the monster's rules are not asked for nothing
        var mates = MatesOf(members);
        for (var i = 0; i < mates.Length; i++) // no foreach: its enumerator allocates
        {
            if (ReferenceEquals(mates[i], this))
            {
                if ((QuestListens & (1 << (int)QuestEventKind.Kill)) != 0) RaiseQuestEvent((args ??= KillArgs(victim)) with { Own = ReferenceEquals(most, this) });
                continue;
            }

            if (mates[i] is not { LeftTheGame: false } other || other.Dead || other.Map != Map ||
                (other.QuestListens & (1 << (int)QuestEventKind.Kill)) == 0) continue;
            if (MathUtils.DistanceApprox(other.PositionX - victim.PositionX, other.PositionY - victim.PositionY) >= PartyExperience.Range) continue;
            var own = ReferenceEquals(most, other);
            told |= own;
            other.RaiseQuestEvent((args ??= KillArgs(victim)) with { Own = own });
        }

        return told;
    }

    /// <summary>He did most of the damage, and neither he nor one of his party struck last: only the goals that say <c>alone</c> hear of it</summary>
    internal void RaiseOwnKillToQuests(Entity victim)
    {
        if ((QuestListens & (1 << (int)QuestEventKind.Kill)) != 0) RaiseQuestEvent(KillArgs(victim) with { OnlyOwn = true });
    }

    private QuestEventArgs KillArgs(Entity victim) =>
        new(QuestEventKind.Kill, _questOptions.KindOf(victim.EntityClass), Called: (victim as MonsterEntity)?.CalledOrEmpty == true, Victim: victim);
}
