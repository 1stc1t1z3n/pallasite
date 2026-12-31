using Pallasite.API.Core.Models;
using Pallasite.API.Game.World;
using Pallasite.Game.Dungeons;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.Quest;

/// <summary>
/// The state of the dungeon prizes of one character (docs/design/dungeons/instances.md section 4). It has no dialogue: the dungeons drive it
/// (<see cref="DungeonManager"/>), and what it saves is described by <see cref="PrizeBook"/>
/// </summary>
[Quest(PrizeBook.QuestId)]
public class DungeonQuest : Quest
{
    public DungeonQuest(QuestState state, IPlayerEntity player) : base(state, player)
    {
    }

    public override void Init()
    {
    }

    /// <summary>
    /// A win: the experience, and when the character still has prizes today, the count, the draw and the state <c>due.id</c> in the same unit.
    /// Past the limit of the day it is the experience alone. Nothing is counted if the reward cannot be given now (the result says so)
    /// </summary>
    internal async Task<(QuestRewardResult Result, bool Counted)> WinAsync(string id, DungeonPrize prize, int today, int seed)
    {
        if (Player is not PlayerEntity player) return (QuestRewardResult.Unavailable, false);
        if (PrizeBook.Due(State) is not null) return (QuestRewardResult.Busy, false); // another prize waits: the win waits for it, it is never dropped
        if (!PrizeBook.CanCount(State)) return (QuestRewardResult.WrongState, false);
        var key = prize.CountKey(id); // the count of the day is shared by the files that name the same key (one cave, a guard in each kingdom)
        var count = PrizeBook.CountOn(State, key, today);
        if (count >= prize.PerDay)
        {
            // the experience alone: no state moves, so nothing can be counted twice
            // a refused write throws (DeadLetterException) and the caller asks again; any other exception is the caller's to judge
            // after the limit of the day: the share the file says of the experience (100 by default), none of the rest
            var share = prize.OverLimitExperience;
            if (share == 0) return (QuestRewardResult.Granted, false);
            var done = await player.GrantAsync(new PlayerEntity.Grant([], 0, share));
            return (done.Outcome == PlayerEntity.GrantOutcome.Granted ? QuestRewardResult.Granted : QuestRewardResult.Unavailable, false);
        }

        var result = await CompleteAsync(State.Name, PrizeBook.DueState(id), new QuestReward(0, prize.Experience),
            () => PrizeBook.Owe(State, key, today, count + 1, seed));
        return (result, result == QuestRewardResult.Granted);
    }

    /// <summary>The prize that waits: yang and items in one unit with the state going to <c>free</c>; with no room, nothing changes and the same draw comes again</summary>
    internal Task<QuestRewardResult> ClaimAsync(uint yang, IReadOnlyList<PrizeItem> items)
    {
        if (PrizeBook.Due(State) is not { } id) return Task.FromResult(QuestRewardResult.WrongState); // nothing waits: a second claim of the same prize gives nothing
        var list = new List<QuestRewardItem>(items.Count);
        foreach (var item in items) list.Add(new QuestRewardItem(item.Item, (byte)item.Count));
        return CompleteAsync(PrizeBook.DueState(id), PrizeBook.Free, new QuestReward(yang, 0, list), () => PrizeBook.Settle(State));
    }
}
