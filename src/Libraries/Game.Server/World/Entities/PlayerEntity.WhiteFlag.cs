using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Game.Types.Skills;
using Pallasite.Game.World.AI;

namespace Pallasite.Game.World.Entities;

/// <summary>
/// The White Flag (docs/design/visibility.md): he is hidden for some seconds, as by the stealth skill, and the monsters that were after him
/// forget him. What ends a stealth ends it too
/// </summary>
public partial class PlayerEntity
{
    private const uint WhiteFlagAffect = 580; // ours
    private const int FlagSeconds = 10, FlagMostSeconds = 60; // for an item table with no number, and the most it may ask

    private TimeSpan? _flagRaisedAt;

    /// <summary>
    /// The item's second value is the seconds hidden and its first the wait for the next one (our reading: no public page gives a number).
    /// Refused, and the flag kept: while already hidden, in a duel, a match or a war, with a trade open, soon after a hit between players, and
    /// during the wait. ponytail: the wait is of this session; a saved clock if a new login turns out to be worth it to anybody
    /// </summary>
    internal async Task RaiseWhiteFlagAsync(ItemInstance flag, ItemData proto)
    {
        if (Dead) return;
        if (Hidden)
        {
            this.SendText(Texts.Items.EffectAlreadyActive);
            return;
        }

        if (InDuel || InMatch || InWar || _pvp.InWar(this) || Trade is not null || SecondsLeft(_lastPlayerFight, _travel.FightSeconds) > 0)
        {
            this.SendText(Texts.Items.FlagNotNow);
            return;
        }

        int Value(int i) => proto.Values is { } v && v.Length > i ? v[i] : 0;
        var seconds = Value(1) > 0 ? Math.Min(Value(1), FlagMostSeconds) : FlagSeconds;
        if (SecondsLeft(_flagRaisedAt, Math.Max(0, Value(0))) is > 0 and var wait)
        {
            this.SendText(Texts.Items.FlagWait, wait);
            return;
        }

        var before = _flagRaisedAt;
        await UseOneAsync(flag, effect: () =>
        {
            _flagRaisedAt = HitClock;
            AddAffect(WhiteFlagAffect, EApplyType.NONE, 0, (uint)EAffectFlags.EUNHYUNG, seconds, 0, evenIfZero: true);
            foreach (var near in NearbyEntities)
            {
                // the aggressive ones see him again when he shows; the others have nothing left against him
                if (near is MonsterEntity { Behaviour: SimpleBehaviour monster }) monster.Forget(Vid);
            }
        }, undo: () =>
        {
            _flagRaisedAt = before;
            RemoveAffects(WhiteFlagAffect);
        });
    }
}
