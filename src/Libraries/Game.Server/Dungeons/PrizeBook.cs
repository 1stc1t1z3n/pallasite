using Pallasite.API.Core.Models;

namespace Pallasite.Game.Dungeons;

/// <summary>
/// What the quest <c>dungeon</c> saves about the prizes (docs/design/dungeons/instances.md section 4), as functions of a <see cref="QuestState"/>:
/// the day and how many prizes of it a dungeon gave (<c>day.id</c>, <c>n.id</c>), and the one that waits (the state <c>due.id</c> and the flag
/// <c>seed</c>). Nothing here waits or saves by itself: the caller writes it inside the unit of a grant, so the count, the seed and the state
/// are all saved or none is.
/// </summary>
internal static class PrizeBook
{
    public const string QuestId = "dungeon";
    public const string Free = "free";
    private const string DuePrefix = "due.";
    private const string SeedFlag = "seed";

    /// <summary>The dungeon whose prize waits, or null</summary>
    public static string? Due(QuestState state) => state.Name.StartsWith(DuePrefix, StringComparison.Ordinal) ? state.Name[DuePrefix.Length..] : null;

    /// <summary>A win can be counted: nothing waits (the entry is refused to who has a prize waiting, so a second one never comes)</summary>
    public static bool CanCount(QuestState state) => state.Name is "" or Free;

    public static string DueState(string id) => DuePrefix + id;

    /// <summary>How many prizes of <paramref name="today"/> this dungeon gave to the character</summary>
    public static int CountOn(QuestState state, string id, int today) => state.GetFlag("day." + id) >= today ? // a clock that went back stays on the day it counted
             state.GetFlag("n." + id) : 0;

    /// <summary>
    /// The minutes until a character may go up again in a dungeon with a wait of <paramref name="wait"/> minutes (0: now). A clock that went back
    /// never makes the wait longer than the whole
    /// </summary>
    public static int MinutesToWait(QuestState state, string id, int wait, int nowMinutes)
    {
        var last = state.GetFlag("in." + id);
        return last == 0 ? 0 : (int)Math.Clamp(last + (long)wait - nowMinutes, 0, wait);
    }

    /// <summary>He goes up now, or with <c>entry.waitMinutes</c> leaves the copy now: the wait is counted from here. Saved by the state's own event</summary>
    public static bool WentIn(QuestState state, string id, int nowMinutes) => state.TrySetFlag("in." + id, nowMinutes);

    /// <summary>He went up, or left, after <paramref name="minutes"/>: on another channel, while that one was kept for his next login here</summary>
    public static bool WentAfter(QuestState state, string id, int minutes) => state.GetFlag("in." + id) > minutes;

    public static int SeedOf(QuestState state) => state.GetFlag(SeedFlag);

    /// <summary>Counts a prize (the state itself moves to <see cref="DueState"/> in the same unit)</summary>
    public static void Owe(QuestState state, string id, int today, int count, int seed)
    {
        state.SetFlag("day." + id, Math.Max(today, state.GetFlag("day." + id)));
        state.SetFlag("n." + id, count);
        state.SetFlag(SeedFlag, seed == 0 ? 1 : seed); // a flag at 0 is a flag that is not there
    }

    /// <summary>The prize was given: the seed goes (the state moves to <see cref="Free"/> in the same unit)</summary>
    public static void Settle(QuestState state) => state.ClearFlag(SeedFlag);
}
