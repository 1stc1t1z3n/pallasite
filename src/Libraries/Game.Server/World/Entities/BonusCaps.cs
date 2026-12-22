using Pallasite.API.Game.Types.Entities;

namespace Pallasite.Game.World.Entities;

/// <summary>
/// BAL-15 (docs/design/bonus-caps.md): the sums of the bonuses against the victim's class and against humans, and of the
/// resistances to each class, are limited when the point is read, so every reader (the hit, the character window, the
/// points packet, <c>/state</c>) sees the same number. Pure: a case table tests it.
/// </summary>
internal static class BonusCaps
{
    /// <summary>The most a sum of items, sash and affects can give of the points against humans and classes, in percent</summary>
    public const int Limit = 30;

    /// <summary>The most block and dodge can give (S2-37): a roll of 100 would make a player immune to normal hits; our choice</summary>
    public const int AvoidLimit = 50;

    public static int LimitOf(EPoint point) => point switch
    {
        EPoint.ATTACK_BONUS_HUMAN or EPoint.ATTACK_BONUS_WARRIOR or EPoint.ATTACK_BONUS_ASSASSIN or
            EPoint.ATTACK_BONUS_SURA or EPoint.ATTACK_BONUS_SHAMAN or
            EPoint.RESIST_WARRIOR or EPoint.RESIST_ASSASSIN or EPoint.RESIST_SURA or EPoint.RESIST_SHAMAN => Limit,
        EPoint.BLOCK or EPoint.DODGE => AvoidLimit,
        _ => int.MaxValue
    };

    /// <summary>The value of a point from the sum of its bonuses: never below zero, and the capped ones never above their limit</summary>
    public static uint Read(EPoint point, int sum) => sum <= 0 ? 0 : (uint)Math.Min(sum, LimitOf(point));
}
