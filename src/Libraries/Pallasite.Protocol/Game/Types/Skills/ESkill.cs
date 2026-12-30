namespace Pallasite.API.Game.Types.Skills;

public enum ESkill : byte
{
    UNKNOWN = 0,

    // Warrior Body
    THREE_WAY_CUT = 1,
    SWORD_SPIN = 2,
    BERSERKER_FURY = 3,
    AURA_OF_THE_SWORD = 4,
    DASH = 5,
    LIFE = 6,

    // Warrior Mind
    SHOCKWAVE = 16,
    BASH = 17,
    STUMP = 18,
    STRONG_BODY = 19,
    SWORD_STRIKE = 20,
    SWORD_ORB = 21,

    // Ninja Dagger
    AMBUSH = 31,
    FAST_ATTACK = 32,
    ROLLING_DAGGER = 33,
    STEALTH = 34,
    POISONOUS_CLOUD = 35,
    INSIDIOUS_POISON = 36,

    // Ninja Bow
    REPETITIVE_SHOT = 46,
    ARROW_SHOWER = 47,
    FIRE_ARROW = 48,
    FEATHER_WALK = 49,
    POISON_ARROW = 50,
    SPARK = 51,

    // Sura Weapons
    FINGER_STRIKE = 61,
    DRAGON_SWIRL = 62,
    ENCHANTED_BLADE = 63,
    FEAR = 64,
    ENCHANTED_ARMOR = 65,
    DISPEL = 66,

    // Sura Magic
    DARK_STRIKE = 76,
    FLAME_STRIKE = 77,
    FLAME_SPIRIT = 78,
    DARK_PROTECTION = 79,
    SPIRIT_STRIKE = 80,
    DARK_ORB = 81,

    // Shaman Dragon
    FLYING_TALISMAN = 91,
    SHOOTING_DRAGON = 92,
    DRAGON_ROAR = 93,
    BLESSING = 94,
    REFLECT = 95,
    DRAGON_AID = 96,

    // Shaman Lightning
    LIGHTNING_THROW = 106,
    SUMMON_LIGHTNING = 107,
    LIGHTNING_CLAW = 108,
    CURE = 109,
    SWIFTNESS = 110,
    ATTACK_UP = 111,

    // Passive Skills
    LEADERSHIP = 121,
    COMBO = 122,
    FISHING = 123,
    MINING = 124,
    LANGUAGE_SHINSOO = 126,
    LANGUAGE_CHUNJO = 127,
    LANGUAGE_JINNO = 128,
    POLYMORPH = 129,

    HORSE_RIDING = 130,
    HORSE_SUMMON = 131,
    HORSE_WILD_ATTACK = 137,
    HORSE_CHARGE = 138,
    HORSE_ESCAPE = 139,
    HORSE_WILD_ATTACK_RANGE = 140,

    ADD_HP = 141,
    PENETRATION_RESISTANCE = 142,

    GUILD_EYE = 151,
    GUILD_BLOOD = 152,
    GUILD_BLESS = 153,
    GUILD_SEONGHWI = 154,
    GUILD_ACCELERATION = 155,
    GUILD_BUNNO = 156,
    GUILD_JUMUN = 157,
    GUILD_TELEPORT = 158,
    GUILD_DOOR = 159,

    // Lycan (our numbers: no client table has them)
    SHRED = 170,
    WOLF_BREATH = 171,
    WOLF_CLAW = 172,
    WOLF_POUNCE = 173,
    CRIMSON_WOLF_SOUL = 174,
    INDIGO_WOLF_SOUL = 175,

    // Seventh and eighth skills (Game:Skills:WardAndBoost): the server's own numbers, listed with what each is for in WardAndBoost
    WARD_SWORD_SPIN = 221,
    WARD_SPIRIT_STRIKE = 222,
    WARD_AMBUSH = 223,
    WARD_FIRE_ARROW = 224,
    WARD_FINGER_STRIKE = 225,
    WARD_DARK_STRIKE = 226,
    WARD_SHOOTING_DRAGON = 227,
    WARD_SUMMON_LIGHTNING = 228,

    BOOST_SWORD_SPIN = 231,
    BOOST_SPIRIT_STRIKE = 232,
    BOOST_AMBUSH = 233,
    BOOST_FIRE_ARROW = 234,
    BOOST_FINGER_STRIKE = 235,
    BOOST_DARK_STRIKE = 236,
    BOOST_SHOOTING_DRAGON = 237,
    BOOST_SUMMON_LIGHTNING = 238,

    SKILL_MAX = 255
}