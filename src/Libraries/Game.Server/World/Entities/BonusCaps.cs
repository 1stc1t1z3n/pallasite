using Pallasite.API.Game.Types.Entities;

namespace Pallasite.Game.World.Entities;

/// <summary>
/// BAL-15 (docs/design/bonus-caps.md): the sums of the bonuses against the victim's class and against humans, and of the
/// resistances to each class, are limited when the point is read, so every reader (the hit, the character window, the
/// points packet, <c>/state</c>) sees the same number. Pure: a case table tests it.
/// </summary>
internal static class BonusCaps
{
    /// <summary>The most a sum of items, sash and affects can give of each of these points, in percent</summary>
    public const int Limit = 30;

    public static bool IsCapped(EPoint point) => point is
        EPoint.ATTACK_BONUS_HUMAN or EPoint.ATTACK_BONUS_WARRIOR or EPoint.ATTACK_BONUS_ASSASSIN or
        EPoint.ATTACK_BONUS_SURA or EPoint.ATTACK_BONUS_SHAMAN or
        EPoint.RESIST_WARRIOR or EPoint.RESIST_ASSASSIN or EPoint.RESIST_SURA or EPoint.RESIST_SHAMAN;

    /// <summary>The value of a point from the sum of its bonuses: never below zero, and the capped ones never above <see cref="Limit"/></summary>
    public static uint Read(EPoint point, int sum) =>
        sum <= 0 ? 0 : IsCapped(point) ? (uint)Math.Min(sum, Limit) : (uint)sum;
}
