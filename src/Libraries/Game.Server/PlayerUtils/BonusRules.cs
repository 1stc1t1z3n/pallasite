namespace Pallasite.Game.PlayerUtils;

/// <summary>
/// The numbers of the item bonuses that raise the regeneration and the experience: HP_REGEN and SP_REGEN, and EXP_DOUBLE_BONUS. The public player
/// sources (the official wiki's list of bonuses and the players' forums) give the percentages an item carries (4, 8, 12, 20 and 30 for the
/// regeneration; 2, 4, 6, 8 and 20 for the chance of experience) and say the experience one is a chance to receive double experience; they
/// do not say how the regeneration is counted. What follows is this server's own reading, set in <c>Game:Battle</c>
/// </summary>
internal static class BonusRules
{
    /// <summary>
    /// What one natural regeneration step gives with the bonus: the step grows by the bonus in percent (30 % is 30 % more), the bonus counted at
    /// <paramref name="scalePercent"/> of its value. A bonus that is not positive changes nothing
    /// </summary>
    public static int Regen(int step, int bonus, int scalePercent) =>
        bonus <= 0 || scalePercent <= 0 ? step : (int)Math.Min(int.MaxValue, step * (100 + (long)bonus * scalePercent / 100) / 100);

    /// <summary>
    /// The experience of a kill: with the bonus as the chance in percent (<paramref name="roll"/> 1 to 100), a lucky kill gives
    /// <paramref name="factor"/> times as much. The roll is only taken when there is a chance (see <see cref="Chance"/>)
    /// </summary>
    public static int Experience(int exp, int chance, int roll, int factor) =>
        chance > 0 && roll <= chance ? (int)Math.Min(int.MaxValue, exp * (long)Math.Max(1, factor)) : exp;

    public static bool Chance(int chance) => chance > 0;
}
