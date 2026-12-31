using Pallasite.Game.Persistence;
using Pallasite.API.Game.Types.Items;

namespace Pallasite.Game;

/// <summary>
/// The six guild skills and the guild's spirit (CG-12, docs/design/guilds/guilds.md): what each skill gives at each level, what a cast costs, the points. Pure
/// functions of the level, so a table of cases proves them. Every percent is cut to a whole number.
/// </summary>
public static class GuildSkills
{
    public const int Count = 6;
    public const int MaxLevel = 7;

    /// <summary>The yang a member pays for each point of spirit he adds</summary>
    public const uint YangPerPoint = 100;

    /// <summary>The client's id of the first of the six (152); 151 is a passive one that does nothing here and is refused</summary>
    public const uint FirstId = 152;

    public const uint LastId = FirstId + Count - 1;

    /// <summary>The affect numbers of the six effects (520 to 525, in the chat-block range that death leaves alone: a member who restarts in the war keeps his blessing); saved with the player, and back only while his guild, the one that gave them, has a war running</summary>
    public const uint FirstAffect = 520;

    /// <summary>Index 0 to 5 of a skill id as the client sends it; -1 for any other number</summary>
    public static int IndexOf(uint id) => id is >= FirstId and <= LastId ? (int)(id - FirstId) : -1;

    public static bool IsAffect(uint type) => type is >= FirstAffect and < FirstAffect + Count;

    /// <summary>The percent each level 7 gives, in the order of the skills: life, spirit, defence, the speeds, the critical chance, the casting speed</summary>
    private static readonly int[] AtMax = [20, 20, 10, 15, 50, 50];

    /// <summary>The percent skill <paramref name="index"/> gives at <paramref name="level"/> (0 at level 0): the maximum times the level over 7, cut down. The public numbers: 20 at level 7, not 19</summary>
    public static int Percent(int index, int level)
    {
        if (index is < 0 or >= Count || level is < 1 or > MaxLevel) return 0;
        return AtMax[index] * level / MaxLevel;
    }

    /// <summary>The spirit one cast of a skill of that level costs, the same for all six: 150 + 150 x level / 7, cut down (171 ... 300); 0 below level 1</summary>
    public static int Cost(int level) => level is < 1 or > MaxLevel ? 0 : 150 + 150 * level / MaxLevel;

    /// <summary>The most spirit a guild of that level keeps: 400 + 100 x (level - 1)</summary>
    public static int MaxSpirit(int guildLevel) => GuildSpirit.Max(guildLevel);

    /// <summary>The spirit now: <c>null</c> is full</summary>
    public static int SpiritNow(int guildLevel, int? stored) => Math.Min(stored ?? int.MaxValue, MaxSpirit(guildLevel));

    /// <summary>The spirit as the client's packet holds it (16 bits)</summary>
    public static ushort Wire(int spirit) => (ushort)Math.Clamp(spirit, 0, ushort.MaxValue);

    /// <summary>The points a guild has had: one for each level after the first</summary>
    public static int PointsEarned(int guildLevel) => Math.Max(0, guildLevel - 1);

    /// <summary>The points free: those earned minus the levels given; never below 0, whatever the level of the guild becomes</summary>
    public static int PointsFree(int guildLevel, IReadOnlyList<byte> levels)
    {
        ArgumentNullException.ThrowIfNull(levels);
        var spent = 0;
        for (var i = 0; i < levels.Count; i++) spent += levels[i];
        return Math.Max(0, PointsEarned(guildLevel) - spent);
    }

    /// <summary>The apply types an effect of skill <paramref name="index"/> puts on a member (Acceleration has two)</summary>
    public static ReadOnlySpan<EApplyType> Applies(int index) => index switch
    {
        0 => [EApplyType.MAX_HP_PCT],
        1 => [EApplyType.MAX_SP_PCT],
        2 => [EApplyType.MALL_DEF_BONUS],
        3 => [EApplyType.MOV_SPEED, EApplyType.ATTACK_SPEED],
        4 => [EApplyType.CRITICAL_PCT],
        5 => [EApplyType.CAST_SPEED],
        _ => [],
    };

    /// <summary>One number of an option array, or <paramref name="fallback"/> when the array is too short or the number is not above 0</summary>
    public static int Option(IReadOnlyList<int>? values, int index, int fallback) =>
        values is not null && (uint)index < (uint)values.Count && values[index] > 0 ? values[index] : fallback;
}
