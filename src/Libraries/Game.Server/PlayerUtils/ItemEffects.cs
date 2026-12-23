using Pallasite.API.Game.Types.Items;

namespace Pallasite.Game.PlayerUtils;

/// <summary>
/// The effects of the consumables that last (the foods, the drinks and the potions of the shop): which of the item_proto's applies the server
/// counts in a character's numbers, and the affect number each one is kept under. An apply that is not here is no effect yet: its item says so and is not used up
/// </summary>
internal static class ItemEffects
{
    /// <summary>The affect of the potions and foods of the "ability up" subtype (item_proto USE subtype 7), by apply: 300 plus the apply, so two different applies never replace one another</summary>
    public const uint AbilityUpAffectBase = 300;

    /// <summary>The affect of the shop's lasting potions (item_proto USE subtype 8, first value 510): the applies it is kept under are told apart by the apply</summary>
    public const uint MallAffect = 510;

    /// <summary>What a food or a drink can give: strength, dexterity, the two grades, the resistance to magic (and the two speeds, which have their own affects)</summary>
    public static bool AbilityUpIsBuilt(EApplyType apply) =>
        apply is EApplyType.STR or EApplyType.DEX or EApplyType.ATT_GRADE_BONUS or EApplyType.DEF_GRADE_BONUS or EApplyType.RESIST_MAGIC;

    /// <summary>What a lasting potion of the shop can give: the speed of the attacks, critical and piercing hits, the shop bonuses, a share of the maximum life and SP</summary>
    public static bool MallIsBuilt(EApplyType apply) =>
        apply is EApplyType.ATTACK_SPEED or EApplyType.CRITICAL_PCT or EApplyType.PENETRATE_PCT or EApplyType.MALL_ATTACK_BONUS
            or EApplyType.MALL_DEF_BONUS or EApplyType.MALL_EXP_BONUS or EApplyType.MALL_ITEM_BONUS or EApplyType.MALL_GOLD_BONUS
            or EApplyType.MAX_HP_PCT or EApplyType.MAX_SP_PCT;
}
