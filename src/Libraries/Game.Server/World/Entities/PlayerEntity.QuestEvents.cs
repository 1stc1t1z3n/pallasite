using Microsoft.Extensions.Logging;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.World;
using Pallasite.Core.Utils;
using Pallasite.Game.Quest;

namespace Pallasite.Game.World.Entities;

// QM-04: the events of this player that its quests listen to. On the tick, like all of the world
public partial class PlayerEntity
{
    /// <summary>Bit per <see cref="QuestEventKind"/>: some quest of this player listens to it. 0 while none does, and then raising costs this one test</summary>
    internal int QuestListens { get; set; }

    internal void RaiseQuestEvent(in QuestEventArgs e)
    {
        var bit = 1 << (int)e.Kind;
        if ((QuestListens & bit) == 0) return;
        foreach (var quest in Quests.Values)
        {
            if (quest is not Quest.Quest q || (q.Listens & bit) == 0) continue;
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
    internal void RaiseKillToQuests(Entity victim)
    {
        var members = Party?.Members;
        if (members is null)
        {
            if ((QuestListens & (1 << (int)QuestEventKind.Kill)) != 0) RaiseQuestEvent(KillArgs(victim));
            return;
        }

        QuestEventArgs? args = null; // made when somebody listens: the monster's rules are not asked for nothing
        var mates = MatesOf(members);
        for (var i = 0; i < mates.Length; i++) // no foreach: its enumerator allocates
        {
            if (ReferenceEquals(mates[i], this))
            {
                if ((QuestListens & (1 << (int)QuestEventKind.Kill)) != 0) RaiseQuestEvent((args ??= KillArgs(victim)));
                continue;
            }

            if (mates[i] is not { LeftTheGame: false } other || other.Dead || other.Map != Map ||
                (other.QuestListens & (1 << (int)QuestEventKind.Kill)) == 0) continue;
            if (MathUtils.DistanceApprox(other.PositionX - victim.PositionX, other.PositionY - victim.PositionY) >= PartyExperience.Range) continue;
            other.RaiseQuestEvent((args ??= KillArgs(victim)));
        }
    }

    private static QuestEventArgs KillArgs(Entity victim) =>
        new(QuestEventKind.Kill, victim.EntityClass, Called: (victim as MonsterEntity)?.CalledOrEmpty == true);
}
