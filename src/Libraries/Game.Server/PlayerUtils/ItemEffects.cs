using Pallasite.API.Game.Types.Entities;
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

    /// <summary>
    /// The affect of the grilled fish that give experience (docs/design/items/experience-fish.md): a slot of its own, so one fish at a time, and it
    /// runs beside the shop's ring or potion (<see cref="MallAffect"/>)
    /// </summary>
    public const uint ExperienceFoodAffect = 570;

    /// <summary>The share of experience a grilled fish adds, in percent; 0 for any other item. Their rows in the item table have no values</summary>
    public static int ExperienceFood(uint item) => item switch
    {
        27879 => 10, // Grilled Sweetfish
        27883 => 50, // Grilled Goldfish
        _ => 0,
    };

    /// <summary>The bonus a grilled fish with no values of its own gives for a time, kept as the food of the same apply is; null for any other item</summary>
    public static (EApplyType Apply, int Seconds, int Value)? GrilledBuff(uint item) => item switch
    {
        27880 => (EApplyType.ATTACK_BONUS_MONSTER, 10 * 60, 5), // Grilled Smelt
        27881 => (EApplyType.MAGIC_ATTACK_BONUS_PER, 10 * 60, 3), // Grilled Shiri: the one bonus that melee and magic hits both read
        _ => null,
    };

    /// <summary>The life a grilled fish with no values of its own gives back at once; 0 for any other item</summary>
    public static int GrilledHeal(uint item) => item == 27882 ? 1000 : 0; // Grilled Mirror Carp

    /// <summary>What a food or a drink can give: strength, dexterity, the two grades, the resistance to magic (and the two speeds, which have their own affects)</summary>
    public static bool AbilityUpIsBuilt(EApplyType apply) =>
        apply is EApplyType.STR or EApplyType.DEX or EApplyType.ATT_GRADE_BONUS or EApplyType.DEF_GRADE_BONUS or EApplyType.RESIST_MAGIC;

    /// <summary>What a juice, a water or a dew can give (docs/design/items/potion-brewing.md)</summary>
    public static bool DrinkIsBuilt(EApplyType apply) =>
        AbilityUpIsBuilt(apply) || apply is EApplyType.MOV_SPEED or EApplyType.ATTACK_SPEED or EApplyType.CRITICAL_PCT or EApplyType.PENETRATE_PCT;

    /// <summary>What a lasting potion of the shop can give: the speed of the attacks and of the casting, critical and piercing hits, the shop bonuses, a share of the maximum life and SP</summary>
    public static bool MallIsBuilt(EApplyType apply) =>
        apply is EApplyType.ATTACK_SPEED or EApplyType.CAST_SPEED or EApplyType.CRITICAL_PCT or EApplyType.PENETRATE_PCT or EApplyType.MALL_ATTACK_BONUS
            or EApplyType.MALL_DEF_BONUS or EApplyType.MALL_EXP_BONUS or EApplyType.MALL_ITEM_BONUS or EApplyType.MALL_GOLD_BONUS
            or EApplyType.MAX_HP_PCT or EApplyType.MAX_SP_PCT;

    /// <summary>
    /// The number the client's affect row asks for: the number of the POINT the apply changes, not the apply's own (the shop's bonus of attack is apply 64
    /// and point 114). The client finds the icon and the text of a lasting potion (affect 510) by it; for the older affects (below 500) it ignores the row and takes
    /// the icon from the affect bits. An apply with no point of its own that is known here gives 0: nothing to find, and no wrong text. What the database keeps is the apply
    /// </summary>
    public static byte PointOf(EApplyType apply) => apply switch
    {
        EApplyType.ENERGY => (byte)EPoint.ENERGY,
        EApplyType.MAX_HP => (byte)EPoint.MAX_HP,
        EApplyType.MAX_SP => (byte)EPoint.MAX_SP,
        EApplyType.CON => (byte)EPoint.HT,
        EApplyType.INT => (byte)EPoint.IQ,
        EApplyType.STR => (byte)EPoint.ST,
        EApplyType.DEX => (byte)EPoint.DX,
        EApplyType.ATTACK_SPEED => (byte)EPoint.ATTACK_SPEED,
        EApplyType.CAST_SPEED => 21, // the point of casting speed; the point enum does not list it
        EApplyType.MOV_SPEED => (byte)EPoint.MOVE_SPEED,
        EApplyType.CRITICAL_PCT => (byte)EPoint.CRITICAL_PERCENTAGE,
        EApplyType.PENETRATE_PCT => (byte)EPoint.PENETRATE_PERCENTAGE,
        EApplyType.RESIST_MAGIC => (byte)EPoint.RESIST_MAGIC,
        EApplyType.ATTACK_BONUS_MONSTER => (byte)EPoint.ATTACK_BONUS_MONSTER,
        EApplyType.MAGIC_ATTACK_BONUS_PER => (byte)EPoint.MAGIC_ATTACK_BONUS,
        EApplyType.MALL_ATTACK_BONUS => (byte)EPoint.MALL_ATT_BONUS,
        EApplyType.MALL_DEF_BONUS => (byte)EPoint.MALL_DEF_BONUS,
        EApplyType.MALL_EXP_BONUS => (byte)EPoint.MALL_EXP_BONUS,
        EApplyType.MALL_ITEM_BONUS => (byte)EPoint.MALL_ITEM_BONUS,
        EApplyType.MALL_GOLD_BONUS => (byte)EPoint.MALL_GOLD_BONUS,
        EApplyType.MAX_HP_PCT => 119, // the points of the share of max life and SP, after the shop's five (114 to 118); the point enum does not list them
        EApplyType.MAX_SP_PCT => 120,
        _ => 0,
    };
}
