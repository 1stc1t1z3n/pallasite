namespace Pallasite.Game;

/// <summary>
/// The most yang a character holds, in one place: every flow that adds yang to a character asks <see cref="Refuses"/> (a pickup,
/// a sale to an NPC, a trade, a private shop, a quest reward, a GM command), so the rule is the same everywhere. A character
/// ends below <see cref="Max"/>; one that has it or more already keeps what it has and gains nothing more until it is below.
/// What is given back (a failed write, a refund, a refused fee) is not a gain: it puts back what was taken, and never asks.
/// </summary>
internal static class YangLimit
{
    /// <summary>A character ends below this much yang, as in the original</summary>
    internal const long Max = 2_000_000_000;

    /// <summary>
    /// True when going from <paramref name="current"/> to <paramref name="final"/> yang ends at <see cref="Max"/> or more and
    /// gains: whoever only gives, or has the limit already and receives nothing, is not refused.
    /// </summary>
    internal static bool Refuses(long current, long final) => final >= Max && final > current;

    /// <summary>Adding <paramref name="add"/> to <paramref name="current"/> is refused</summary>
    internal static bool RefusesAdding(long current, long add) => Refuses(current, current + add);

    /// <summary>The most one amount (a pile, a table's yang) may be: what a character can hold, so one that is more could never be picked up</summary>
    internal const uint MostOneAmount = (uint)(Max - 1);

    /// <summary><paramref name="amount"/> cut to <see cref="MostOneAmount"/></summary>
    internal static uint CutAmount(long amount) => (uint)Math.Clamp(amount, 0, MostOneAmount);
}
