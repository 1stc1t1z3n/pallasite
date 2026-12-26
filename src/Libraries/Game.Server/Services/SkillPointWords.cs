using Pallasite.API.Game.Types.Items;

namespace Pallasite.Game.Services;

/// <summary>
/// The words a skill table uses for what a skill changes (its "point on" columns) and the bonus the server reads for each.
/// Most are the name of an <see cref="EApplyType"/>; the rest are older names for one.
/// </summary>
internal static class SkillPointWords
{
    private static readonly Dictionary<string, EApplyType> Aliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ATT_GRADE"] = EApplyType.ATT_GRADE_BONUS,
        ["ATT_SPEED"] = EApplyType.ATTACK_SPEED,
        ["CRITICAL"] = EApplyType.CRITICAL_PCT,
        ["CASTING_SPEED"] = EApplyType.CAST_SPEED,
        ["RESIST_NORMAL"] = EApplyType.NORMAL_HIT_DEFEND_BONUS,
        ["HIT_HP_RECOVER"] = EApplyType.SKILL_HIT_HP,
        ["HIT_SP_RECOVER"] = EApplyType.SKILL_HIT_SP,
        ["MANASHIELD"] = EApplyType.MANASHIELD,
    };

    /// <summary>Words that are known and change no bonus: nothing, or a heal of life or SP (which the skill code reads from the word itself)</summary>
    public static bool IsPlain(string word) =>
        string.IsNullOrWhiteSpace(word) || word.Equals("NONE", StringComparison.OrdinalIgnoreCase) ||
        word.Equals("HP", StringComparison.OrdinalIgnoreCase) || word.Equals("SP", StringComparison.OrdinalIgnoreCase);

    /// <summary>The bonus a word stands for, or <c>NONE</c> when it is a plain word; false when the server does not know it</summary>
    public static bool TryParse(string word, out EApplyType apply)
    {
        apply = EApplyType.NONE;
        if (IsPlain(word)) return true;
        word = word.Trim();
        if (Aliases.TryGetValue(word, out apply)) return true;
        // a number is not a word of the table: Enum.TryParse would take it for the value of an apply
        return !char.IsDigit(word[0]) && Enum.TryParse(word, true, out apply) && Enum.IsDefined(apply);
    }
}
