using Pallasite.Core.Constants;

namespace Pallasite.Game;

/// <summary>
/// The experience of a monster kill shared by a party (BAL-05). Pure sums, no state: the caller picks who is eligible
/// and the bonus (see <c>docs/design/party-experience.md</c>).
/// </summary>
internal static class PartyExperience
{
    /// <summary>Members within this distance of the kill (game units) share it; the same range as the alignment share</summary>
    public const int Range = AlignmentRules.PartyRange;

    /// <summary>Extra percent once a party has been together this long</summary>
    public const int TimeBonusPercent = 5;

    /// <summary>How long a party has to be together for <see cref="TimeBonusPercent"/></summary>
    public static readonly TimeSpan TimeBonusAfter = TimeSpan.FromMinutes(30);

    /// <summary>The party's distribution mode of equal parts; 0 is by level</summary>
    public const byte EqualParts = 1;

    /// <summary>
    /// The experience of each member (same order as <paramref name="levels"/>), before the server rate. The pool is the monster's
    /// experience plus <paramref name="bonusPercent"/>; it is split in equal parts (<paramref name="byLevel"/> false) or in
    /// proportion to the levels, then each share takes the level-difference factor of that member against the monster.
    /// With one member and no bonus it is exactly the solo kill.
    /// </summary>
    public static void Split(int monsterExp, uint monsterLevel, ReadOnlySpan<uint> levels, int bonusPercent, bool byLevel,
        Span<int> shares, bool boss = false)
    {
        shares.Clear();
        long sum = 0;
        foreach (var level in levels) sum += byLevel ? Math.Max(level, 1u) : 1;
        if (sum == 0 || monsterExp <= 0) return;

        for (var i = 0; i < levels.Length; i++)
        {
            var factor = ExperienceConstants.GetPercent(levels[i], monsterLevel, boss);
            var weight = byLevel ? Math.Max(levels[i], 1u) : 1;
            var weighted = (long)monsterExp * (100 + Math.Max(bonusPercent, 0)) * weight * factor;
            shares[i] = (int)Math.Min(int.MaxValue, weighted / (100L * sum * 100));
        }
    }

    /// <summary>
    /// A kill never gives a player more than a tenth of the experience their level needs (BAL-04). Applied to each member's final
    /// share, after the level factor and the server rate, so the rate cannot be a way around it. Nothing at the last level
    /// (<paramref name="needed"/> 0: no experience is given there at all).
    /// </summary>
    public static int Cap(int exp, uint needed) => needed == 0 ? exp : (int)Math.Min(exp, needed / CapDivisor);

    /// <summary>The cap is this fraction of the level's experience: a tenth</summary>
    public const int CapDivisor = 10;

    /// <summary>The same as an array (for the tests)</summary>
    public static int[] Split(int monsterExp, uint monsterLevel, ReadOnlySpan<uint> levels, int bonusPercent, bool byLevel,
        bool boss = false)
    {
        var shares = new int[levels.Length];
        Split(monsterExp, monsterLevel, levels, bonusPercent, byLevel, shares, boss);
        return shares;
    }
}
