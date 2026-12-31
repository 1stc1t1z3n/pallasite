using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Game.Types.Skills;
using Pallasite.Game.Persistence;
using Pallasite.Game.Quest.Scripts;
using Pallasite.Game.World.AI;

namespace Pallasite.Game.World.Entities;

/// <summary>
/// The White Flag (docs/design/world/visibility.md): he is hidden for some seconds, as by the stealth skill, and the monsters that were after him
/// forget him. What ends a stealth ends it too
/// </summary>
public partial class PlayerEntity
{
    private const uint WhiteFlagAffect = 580; // ours
    private const int FlagSeconds = 10, FlagMostSeconds = 60; // for an item table with no number, and the most it may ask

    /// <summary>The server's own row in the quest states: when the next flag may go up, in seconds as the quests count them</summary>
    private const string FlagRow = "_white_flag";

    private DateTimeOffset _flagFreeAt;

    private void NoteFlagWait(IReadOnlyCollection<QuestStateData>? saved)
    {
        var until = saved?.FirstOrDefault(s => s.QuestId == FlagRow)?.Flags.FirstOrDefault(f => f.Key == UntilFlag).Value ?? 0;
        if (until > 0) _flagFreeAt = ScriptQuest.Epoch.AddSeconds(until);
    }

    /// <summary>
    /// The item's second value is the seconds hidden and its first the wait for the next one (our reading: no public page gives a number).
    /// Refused, and the flag kept: while already hidden, in a duel, a match or a war, with a trade open, soon after a hit between players, and
    /// during the wait, which is saved with the character
    /// </summary>
    internal async Task RaiseWhiteFlagAsync(ItemInstance flag, ItemData proto)
    {
        if (Dead) return;
        if (Hidden || HasAffect(WhiteFlagAffect))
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
        var rest = Math.Max(0, Value(0));
        var left = Math.Min(rest, (int)Math.Ceiling((_flagFreeAt - UtcNow).TotalSeconds)); // never more than the item asks
        if (left > 0)
        {
            this.SendText(Texts.Items.FlagWait, left);
            return;
        }

        var before = _flagFreeAt;
        _flagFreeAt = UtcNow.AddSeconds(rest); // before the write: a second flag finds it
        try
        {
            await UseOneAsync(flag, effect: () =>
            {
                AddAffect(WhiteFlagAffect, EApplyType.NONE, 0, (uint)EAffectFlags.EUNHYUNG, seconds, 0, evenIfZero: true);
                SaveQuestState(new QuestStateData(FlagRow, "", [new(UntilFlag, (int)Math.Ceiling((_flagFreeAt - ScriptQuest.Epoch).TotalSeconds))]));
            }, undo: () => RemoveAffects(WhiteFlagAffect));
        }
        catch
        {
            _flagFreeAt = before;
            throw;
        }

        foreach (var near in NearbyEntities)
        {
            // the aggressive ones see him again when he shows; the others have nothing left against him
            if (near is MonsterEntity { Behaviour: SimpleBehaviour monster }) monster.Forget(Vid);
        }
    }
}
