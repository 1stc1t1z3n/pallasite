using Pallasite.API.Game.Types.Items;

namespace Pallasite.Game.PlayerUtils;

/// <summary>Consumables whose bonus for a time is told by their number (docs/design/items/items-use.md): firecrackers, the two goodies and the fish that hides</summary>
internal static class TimedItems
{
    /// <summary>One affect for all the goodies of a kind: a new one starts it again</summary>
    public const uint Goodies = 300, WarmWine = 302, Firecracker = 224, Unseen = 299;

    private static readonly (EApplyType, int)[] Small = [(EApplyType.STUN_PCT, 5)], Big = [(EApplyType.STUN_PCT, 30)];

    private static readonly (EApplyType, int)[] Treat =
        [(EApplyType.MOV_SPEED, 10), (EApplyType.MALL_ATTACK_BONUS, 5), (EApplyType.MALL_EXP_BONUS, 10)];

    private static readonly (EApplyType, int)[] Hidden = [(EApplyType.NONE, 0)];

    /// <param name="Restarts">false: refused while it runs</param>
    public static (uint Affect, int Seconds, (EApplyType Apply, int Value)[] Bonuses, bool Restarts)? Of(uint item) => item switch
    {
        50107 => (Firecracker, 10 * 60, Small, true),
        50108 => (Firecracker, 5 * 60, Big, true),
        50183 => (Goodies, 30 * 60, Treat, true),
        50216 => (WarmWine, 30 * 60, Treat, false),
        27877 => (Unseen, 5 * 60, Hidden, true),
        _ => null,
    };
}
