using System.Globalization;
using System.Collections.Concurrent;
using Pallasite.Game.World;
using Pallasite.Game.Dungeons;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Net.Sockets;
using Pallasite.API.Game.Types.Monsters;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Pallasite;
using Pallasite.API;
using Pallasite.API.Core.Timekeeping;
using Pallasite.Caching;
using Pallasite.Caching.InMemory;
using Pallasite.Core.Networking;
using Pallasite.Networking;
using Pallasite.API.Core.Models;
using Pallasite.API.Extensions;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Game.Types.Players;
using Pallasite.API.Game.World;
using Pallasite.API.Packets;
using Pallasite.API.Packets.Skills;
using Pallasite.Auth;
using Pallasite.Auth.Persistence;
using Pallasite.Game;
using Pallasite.Game.Extensions;
using Pallasite.Game.Services;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Pallasite.Single;
using Xunit;

namespace E2E;

/// <summary>
/// The <c>Single</c> server (auth + game) in this process, with its own SQLite database in a temp folder,
/// in-memory cache and free ports, so test classes run in parallel without Docker.
/// Use it as a class fixture (one server per test class) or create one inside a test.
/// </summary>
/// <remarks>
/// The migration seed already has the account <c>admin</c> with the character <c>Admin</c> as PID 1, which is
/// the only player in the <c>Operator</c> group (<c>PermUser</c>). Characters the bots create start at PID 2.
/// The server runs in <c>Development</c>: outside it the seeded Operator grant of PID 1 is removed at startup.
/// </remarks>
public sealed class TestServer : IAsyncLifetime
{
    public const string Password = "e2e-password";

    /// <summary>Map hosted by the test server; it covers the SHINSOO start position</summary>
    public const string MapName = "metin2_map_a1";

    /// <summary>Where a new SHINSOO character (the default empire of a new account) spawns</summary>
    public const int StartX = 475000, StartY = 966100;

    /// <summary>The town point of the map (maps/&lt;map&gt;/Town.txt), the same for every empire</summary>
    public const int TownX = 409600 + 65_000, TownY = 896000 + 70_000;

    /// <summary>Monster of the <c>mob_proto</c> seed: Wild Dog, level 1, 126 HP, 15 XP</summary>
    public const uint WildDog = 101;

    /// <summary>Item of the <c>item_proto</c> seed: Sword+0, one per slot</summary>
    public const uint Sword = 10;

    /// <summary>
    /// A weapon metin stone (5 % penetration) that the <c>item_proto</c> seed does not have: <see cref="SeedItems"/>
    /// adds it (F2-17)
    /// </summary>
    public const uint PenetrationStone = 28030;

    /// <summary>A body armour and a body costume (F2-05) that the <c>item_proto</c> seed does not have</summary>
    public const uint Armour = 11010, BodyCostume = 41001, TimedCostume = 41002, Sash = 85004;

    /// <summary>A bow and its arrows, not in the seed either: the archer of the E2E</summary>
    public const uint Bow = 2000, Arrows = 8000;

    /// <summary>An add bonus item (USE_ADD_ATTRIBUTE), not in the seed either (F2-17)</summary>
    public const uint AddBonus = 71085;

    /// <summary>Items that give the no-death-loss affect: one with a table apply (none), one whose apply is the server's own</summary>
    public const uint SparingScroll = 71200, SparingScrollOwnApply = 71201;

    /// <summary>The prism (Vidro da Perspicácia) an item link in the chat uses up, not in the seed</summary>
    public const uint Prism = 71113;

    /// <summary>Leather shoes, not in the seed either: the movement speed tests give them a bonus</summary>
    public const uint Boots = 15000;
    /// <summary>A quest item (QM-05): not tradable, sellable, storable or fit for a private shop</summary>
    public const uint QuestClaw = 30028;

    /// <summary>
    /// Test items for the Lycan, not in the seed: a claw; his armour (closed to the four classes and marked his; bleeding on every plain
    /// hit); a helmet anybody wears (strong 50 % against Lycans, 10 % defence against them and 20 % against claws)
    /// </summary>
    public const uint LycanClaw = 69001, LycanArmour = 69002, LycanBaneHelmet = 69003;

    /// <summary>The sash cleaning scroll (USE_DETACHMENT, VALUE0 7), not in the seed either (F2-24)</summary>
    public const uint SashClean = 85009;

    /// <summary>The item that gives one <c>/stat-</c> (USE_SPECIAL), not in the seed either (S2-06)</summary>
    public const uint StatReset = 70014;

    /// <summary>Purple Potion (L), USE_ABILITY_UP: movement speed +40 for 600 s, not in the seed either</summary>
    public const uint SpeedPotion = 27105;

    /// <summary>Marked not to be dropped, and marked not to be given away (the flags of the proto)</summary>
    /// <summary>The claw's flags in the table: the four that keep it to its owner (class quests need them), or 0 as in the realm's table, where the server binds what a file quest drops</summary>
    public uint ClawAntiFlags { get; init; } = (uint)(EAntiFlags.GIVE | EAntiFlags.SELL | EAntiFlags.SAFEBOX | EAntiFlags.MYSHOP);

    public const uint NoDropItem = 29011, NoGiveItem = 29012;

    /// <summary>The red firework, not in the seed either</summary>
    public const uint RedFirework = 50103;

    /// <summary>A food (USE_ABILITY_UP: strength +10 for 600 s), a lasting shop potion (USE_AFFECT, 510: +50 % experience for 1800 s), a scroll of the city (USE subtype 1), a drink with an apply nobody counts yet (USE_ABILITY_UP: cast speed) and an item with no rule at all (USE subtype 10)</summary>
    public const uint StrengthFood = 29001, ExperiencePotion = 29002, TownScroll = 29003, CastSpeedDrink = 29004, UselessItem = 29005, ReturnScroll = 29006, PolymorphBall = 29007, HorseSeal = 50051, HorseMedal = 50050, HorseBook = 50052, MilitaryBook = 50053, RidingManual = 50060, HorseHay = 50054, HorseCarrot = 50055, HorseHerb = 50057;

    /// <summary>A red potion (USE_POTION: 300 HP over time) and a quick one (USE_POTION_NODELAY: 100 HP at once)</summary>
    public const uint HastePotion = 29008, AntidotePerch = 27874, GrilledSmelt = 27880, GrilledShiri = 27881, GrilledMirrorCarp = 27882, StoneHandbook = 39027;
    public const uint SunElixir = 39037, SunElixirMedium = 39038, SunElixirLargest = 72726, SunElixirNoCharge = 39039;
    public const uint ExtractionScroll = 25100, CorrectionScroll = 39033, StoneBag = 27999, BigFirecracker = 50108, Goodies = 50183, WarmWine = 50216, HidingFish = 27877;
    public const uint StoneCompass = 27989, FruitOfLife = 39032, ColourlessRocket = 71013, HorseCallBook = 50061, PolymorphBook = 50314, KeptTrinket = 70251, SpouseCharm = 70302, EmptyPolymorphBook = 50315, ShopFruit = 71107, ShopCorrection = 71109;
    public const uint RedPotion = 27010, QuickPotion = 27011, NewcomerPotion = 27001;
    /// <summary>The helmets of the four classes (QC-02), level 0</summary>
    public static readonly uint[] Helmets = [12200, 12340, 12480, 12620];

    /// <summary>The weapons the clapper quest gives: long sword, dagger, long bow, iron fan</summary>
    public static readonly uint[] QuestWeapons = [20, 1001, 2010, 7010, 11210, 11410, 11610, 11810]; // the weapons and the armours of the quests, all given as a test weapon

    /// <summary>A potion that stacks (the proto's stackable flag), up to 200 a stack</summary>
    public const uint StackPotion = 27030;

    /// <summary>Fishing: three rods (+1 to +3), a bait that stacks and a fish</summary>
    public const uint FishingRod1 = 27401, FishingRod2 = 27402, FishingRod3 = 27403, FishingBait = 27410, Perch = 27420;

    /// <summary>Fishing extras: the grilled perch (and a second fish for the list of the Book), a Marble, a Book (a special item) and the campfire's item</summary>
    public const uint GrilledPerch = 27421, FishingMarble = 27430, FishingBook = 27440, CampfireItem = 27450, GrilledTrout = 27422;

    /// <summary>Mining: ten pickaxes (+0 to +9), a raw ore and its refined ore, a spirit stone, the race of a vein and two NPCs</summary>
    /// <summary>Ore in jewellery: the diamond that opens a place, two ores, a bracelet and the same one a grade up; the Mining Guide</summary>
    public const uint Diamond = 81001, CopperOre = 81002, JadeOre = 81003, Bracelet = 81004, BraceletUpgraded = 81005, MiningGuide = 50600;

    /// <summary>Which ore fits which piece (jewellery_ores.txt)</summary>
    internal string JewelleryOres { get; init; } = $"{CopperOre} {Bracelet}-{BraceletUpgraded}\n";

    /// <summary>A material: nothing is done with it by itself</summary>
    public const uint PlainMaterial = 27799;

    /// <summary>The bundle that opens a private shop</summary>
    public const uint Bundle = 50200;

    /// <summary>The silk bundle: it opens a shop, is not used up and remembers the prices</summary>
    public const uint SilkBundle = 71049;

    /// <summary>One of its other numbers</summary>
    public const uint OtherSilkBundle = 72007;

    public const uint BraveryCape = 70038;

    /// <summary>A hair style costume and the shape it puts on the head</summary>
    public const uint HairStyle = 45001, HairStyleShape = 1001;

    public const uint Pickaxe0 = 27501, RawOre = 27520, RefinedOre = 27521, SpiritStone = 27522, RawOre2 = 27523, RefinedOre2 = 27524, VeinRace = 27530, Smith = 27531, OtherSmith = 27532;

    /// <summary>The Biologist: a piece, a stone and a box of a first step, an elixir, a piece and a stone of a second</summary>
    public const uint BioPiece1 = 27541, BioStone1 = 27542, BioBox1 = 27543, BioElixir = 27544, BioPiece2 = 27545, BioStone2 = 27546;

    /// <summary>The NPC that is the campfire in the fishing tests (an NPC of the realm: the wild dog made an NPC)</summary>
    public const uint CampfireNpc = 20_950;

    /// <summary>The Alchemist (docs/design/items/alchemist.md), his fragment, and two swords of level 50 and 34</summary>
    public const uint Alchemist = 27610, Fragment = 27600, Sword50 = 27601, Sword34 = 27602, Sword55 = 27603, Crystal = 27604;

    /// <summary>Brewing (docs/design/items/potion-brewing.md), all invented: a brewer, two herbs, a bottle, a juice, a water from level 32 and a dew</summary>
    public const uint Brewer = 27620, Herb = 27621, Lilac = 27622, Bottle = 27623, Juice = 27624, Water = 27625, Dew = 27626;

    /// <summary>A box (S2-68) whose group (<c>special_item_group.txt</c>) gives a Sword and 777 yang, both for sure</summary>
    public const uint PrizeBox = 27060;

    /// <summary>A weapon of a family that is made with average and skill damage</summary>
    public const uint DamageSword = 180;

    /// <summary>The chests and their keys, matched by the first value; the gold chest gives a sword, the silver one 777 yang</summary>
    public const uint GoldChest = 50006, SilverChest = 50007, GoldKey = 50008, SilverKey = 50009;

    /// <summary>A key and a chest whose first value is 0: they never match</summary>
    public const uint BlankKey = 50015, BlankChest = 50016;

    /// <summary>The group of <see cref="PrizeBox"/></summary>
    public const string SpecialItemGroup = "Group PrizeBox\n{\n\tVnum\t27060\n\tType\tpct\n\t1\t10\t1\t100\n\t2\t1\t777\t100\n}\n" +
        "Group GoldChest\n{\n\tVnum\t50006\n\tType\tpct\n\t1\t10\t1\t100\n}\n" +
        "Group SilverChest\n{\n\tVnum\t50007\n\tType\tpct\n\t1\t1\t777\t100\n}\n" +
        // a group on a key and on the blank chest: neither may be opened by it
        "Group KeyAsBox\n{\n\tVnum\t50008\n\tType\tpct\n\t1\t10\t1\t100\n}\n" +
        "Group BlankChest\n{\n\tVnum\t50016\n\tType\tpct\n\t1\t10\t1\t100\n}\n";

    /// <summary>The soul stone (S1-111), not in the seed either</summary>
    public const uint SoulStone = 50513;

    public const uint ZenBean = 70102;
    public const uint GrilledSweetfish = 27879, GrilledGoldfish = 27883;
    public const uint SkillResetDocument = 71003;

    /// <summary>The first of the three books of the Leadership (50301 to 50303); the Combo's three follow (50304 to 50306)</summary>
    public const uint LeadershipBook = 50301, ComboBook = 50304;

    /// <summary>The first of the three language books, Shinsoo's (50311 to 50313)</summary>
    public const uint LanguageBook = 50311;

    /// <summary>A book of Three Way Cut (a skill book: the skill is its first value), not in the seed either</summary>
    public const uint SkillBook = 50401;

    /// <summary>Four levels of one sword (the last has no next one) and the material of their refine set (F2-03)</summary>
    public const uint RefineSword = 5000, RefineMaterial = 9001, RefineStone = 9104;

    /// <summary>Special items for the two special places: a charm in the operator's list of the items that halve the loss at a death, and the original's item of faster rank by kill</summary>
    public const uint HalvingCharm = 72001, FasterRankRing = 70051;

    /// <summary>The Book of Forgetfulness and the Horse Medal, by their own numbers</summary>
    public const uint ForgettingBook = 70037;

    /// <summary>The White Flag, by its own number: 60 s between two, 10 s hidden</summary>
    public const uint WhiteFlag = 70008;

    /// <summary>Classic items of the special places, by their own numbers</summary>
    public const uint ThiefGloves = 72004, LeaderBook = 70003, GoddessTear = 70012, LucyRing = 70049, ClassicExperienceRing = 70005, FugitiveCape = 70048;

    /// <summary>A ring of +50 % experience and a medal of +20 % (kinds written by the test: <c>Game:Special:Kinds</c>)</summary>
    public const uint ExperienceRing = 72101, ExperienceMedal = 72102, LoveAmulet = 71145, TimedFeather = 71199;

    /// <summary>The refine table of the tests (<c>refine_proto.txt</c>): set 7, 10 000 yang, 60 %, 2 of the material</summary>
    public const string RefineProto = "7 10000 60 9001 2\n";

    /// <summary>The random bonus table of the tests (<c>item_attr.txt</c>): one weapon bonus, critical 1-10 %</summary>
    public const string ItemAttr = "CRITICAL_PCT 10 1 2 3 5 10 5 0 0 0 0 0 0 0\n";

    /// <summary>
    /// <c>mob_drop_item.txt</c>: the dog's drop group, 3 of an item that is not in the <c>item_proto</c> seed. A kill
    /// skips items without a proto, so no test ever gets it on the ground; the target board (F2-15) lists it.
    /// </summary>
    public const uint WildDogListedItem = 99_999;

    public const byte WildDogListedItemCount = 3;

    // one warrior skill of group A (Three-Way Cut), for the soul stone: the columns ParserService reads
    // 1: a melee hit of a fixed 400 (the tables write the damage negative) at what is aimed at (3 hits, a packet each); 2: a spin around its user, 300 on
    // every victim within 500, 5 at most; 16: a small hit on the one aimed at and all around it, no MaxHit
    private const string SkillTable =
        "1\tThreeWayCut\t1\t1\t40\t0\tNONE\t-400\t0\t0\t0\t0\t-400\t0\tATTACK\t\tNONE\t0\t0\t\t0\t0\tMELEE\t3\t1\t500\t0\n" +
        "2\tSwordSpin\t1\t1\t40\t0\tNONE\t-300\t0\t0\t0\t60\t-300\t0\tATTACK,SELF_ONLY,SPLASH\t\tNONE\t0\t0\t\t0\t0\tMELEE\t5\t1\t0\t500\n" +
        "16\tShockwave\t1\t1\t40\t0\tNONE\t-60\t0\t0\t0\t0\t-60\t0\tATTACK,SPLASH\t\tNONE\t0\t0\t\t0\t0\tMELEE\t0\t1\t500\t500\n" +
        // 5: a charge skill, fast for 3 s and a -300 hit when used again or on a victim
        "5\tDash\t1\t1\t40\t0\tHP\t-300\t0\t0\t0\t0\t-300\t0\tATTACK,USE_MELEE_DAMAGE,SPLASH,CRUSH\t\tMOV_SPEED\t150\t3\t\t0\t0\tMELEE\t4\t1\t0\t200\n" +
        // 78: a toggle that strikes on its own, -1000 magic, 10 SP to start and 1 SP a second for 20 s
        "78\tFlameSpirit\t3\t1\t40\t0\tHP\t-1000\t10\t20\t1\t0\t-1000\t0\tATTACK,COMPUTE_MAGIC_DAMAGE,SPLASH,TOGGLE\t\tNONE\t0\t0\t\t0\t0\tMAGIC\t1\t1\t800\t0\n" +
        // one attack skill for each of the other classes: 32 (ninja), 61 (sura), 93 (shaman), and the chain lightning 108
        // 47: the arrow shower, a bow skill of the ninja (12 hits) with a small hit
        // 46: the double shot, a bow skill of the ninja whose table gives ONE hit (60) for the whole volley
        "46\tRepetitiveShot\t2\t1\t1\t0\tHP\t-60\t0\t0\t0\t0\t-60\t0\tATTACK\t\tNONE\t0\t0\t\t0\t0\tRANGE\t1\t1\t2000\t0\n" +
        // 76 (sura) and 91 (shaman): skills that are thrown, named with FlyTargeting and shot with Shoot like the archer's
        "76\tDarkStrike\t3\t1\t1\t0\tHP\t-60\t0\t0\t0\t0\t-60\t0\tATTACK\t\tNONE\t0\t0\t\t0\t0\tMAGIC\t1\t1\t2000\t0\n" +
        "91\tFlyingTalisman\t4\t1\t1\t0\tHP\t-60\t0\t0\t0\t0\t-60\t0\tATTACK\t\tNONE\t0\t0\t\t0\t0\tMAGIC\t1\t1\t2000\t0\n" +
        "47\tArrowShower\t2\t1\t40\t0\tHP\t-5\t0\t0\t0\t0\t-5\t0\tATTACK\t\tNONE\t0\t0\t\t0\t0\tRANGE\t12\t1\t2000\t0\n" +
        // 107: the shaman's summoned lightning, a magic skill with a splash of 400 and a stun, as the realm's table has it
        "107\tSummonLightning\t4\t1\t1\t0\tHP\t-(40 + 4*lv + (13*iq+7*mwep+number(iq*5,iq*16))*ar*k)\t50+150*k\t\t\t15\t-(40 + 4*lv + (13*iq+7*mwep+number(iq*5,iq*16))*ar*k)\t\tATTACK,SPLASH,ATTACK_STUN\t\tNONE\t50+1000*k/6\t5\t\t0\t0\tMAGIC\t15\t0.8\t1500\t400\t50+150*k\n" +
        "32\tFastAttack\t2\t1\t40\t0\tHP\t-300\t0\t0\t0\t0\t-300\t0\tATTACK\t\tNONE\t0\t0\t\t0\t0\tMELEE\t3\t1\t500\t0\n" +
        "61\tFingerStrike\t3\t1\t40\t0\tHP\t-300\t0\t0\t0\t0\t-300\t0\tATTACK\t\tNONE\t0\t0\t\t0\t0\tMELEE\t3\t1\t500\t0\n" +
        "93\tDragonRoar\t4\t1\t40\t0\tHP\t-300\t0\t0\t0\t0\t-300\t0\tATTACK\t\tNONE\t0\t0\t\t0\t0\tMAGIC\t3\t1\t500\t0\n" +
        "108\tLightningClaw\t4\t1\t40\t0\tHP\t-40*(1-chain*0.13)\t0\t0\t0\t0\t-40*(1-chain*0.13)\t0\tATTACK\t\tNONE\t0\t0\t\t0\t0\tMAGIC\t7\t0.8\t2500\t0\n" +
        // 17: a hit that throws its victim; 109: heals 50 HP and always cures; 110: +20 speed for a minute, on a party member
        "17\tBash\t1\t1\t40\t0\tNONE\t-30\t0\t0\t0\t0\t-30\t0\tATTACK,CRUSH\t\tNONE\t0\t0\t\t0\t0\tMELEE\t1\t1\t500\t0\n" +
        "109\tCure\t1\t1\t40\t0\tHP\t50\t0\t0\t0\t0\t50\t0\tREMOVE_BAD_AFFECT\t\tNONE\t100\t0\t\t0\t0\tNORMAL\t1\t1\t1000\t0\n" +
        "110\tSwiftness\t1\t1\t40\t0\tMOV_SPEED\t20\t0\t60\t0\t0\t20\t0\t\t\tNONE\t0\t0\t\t0\t0\tNORMAL\t1\t1\t1000\t0\n" +
        // 4, 94 and 34 as the client's table words them: a buff of an old name (ATT_GRADE, RESIST_NORMAL) and a flag with no point
        "4\tAuraOfTheSword\t1\t1\t40\t0\tATT_GRADE\t30\t0\t60\t0\t0\t30\t0\t\t\tNONE\t0\t0\t\t0\t0\tNORMAL\t1\t1\t1000\t0\n" +
        "94\tBlessing\t4\t1\t40\t0\tRESIST_NORMAL\t12\t0\t60\t0\t0\t12\t0\t\t\tNONE\t0\t0\t\t0\t0\tNORMAL\t1\t1\t1000\t0\n" +
        "34\tStealth\t2\t1\t40\t0\tNONE\t0\t0\t60\t0\t0\t0\t0\t\tEUNHYUNG\tNONE\t0\t0\t\t0\t0\tNORMAL\t1\t1\t1000\t0\n" +
        // 63 (enchanted blade) and 79 (dark protection) as the table words them: the steal of life, and the share the spirit takes
        "63\tEnchantedBlade\t3\t1\t40\t0\tHIT_HP_RECOVER\t20\t0\t60\t0\t0\t20\t0\t\t\tNONE\t0\t0\t\t0\t0\tNORMAL\t1\t1\t1000\t0\n" +
        // 3 (berserk: speed, as its row does) and 64 (fear: a flag and no point), both on their user
        "3\tBerserk\t1\t1\t40\t0\tATT_SPEED\t50*k\t0\t60\t0\t0\t50*k\t0\tSELF_ONLY\t\tNONE\t0\t0\t\t0\t0\tNORMAL\t1\t1\t0\t0\n" +
        "64\tFear\t3\t1\t40\t0\tNONE\t0\t0\t60\t0\t0\t0\t0\tSELF_ONLY\tTERROR\tNONE\t0\t0\t\t0\t0\tNORMAL\t1\t1\t0\t0\n" +
        "79\tDarkProtection\t3\t1\t40\t0\tMANASHIELD\t40\t0\t60\t0\t0\t40\t0\t\t\tNONE\t0\t0\t\t0\t0\tNORMAL\t1\t1\t1000\t0\n";

    private const string MobDropItems = "Group\tDog\n{\n\tMob\t101\n\tType\tdrop\n\t1\t99999\t3\t0.0001\n}\n";

    /// <summary>Needed XP per level in the <c>exp.csv</c> seed (level 1 needs 300)</summary>
    private const string ExperienceTable = "300\n800\n1500\n2500\n4300\n";

    public static readonly TimeSpan StartTimeout = TimeSpan.FromSeconds(60);
    public static readonly TimeSpan StopTimeout = TimeSpan.FromSeconds(10);
    public static readonly TimeSpan ConditionTimeout = TimeSpan.FromSeconds(10);

    private readonly string _dataDir = Directory.CreateTempSubdirectory("qc-e2e-").FullName;
    private readonly CapturingLoggerProvider _logs = new();
    private readonly System.Collections.Concurrent.ConcurrentQueue<(string User, LoginStep Step, DateTime At)> _loginSteps = new();
    private IHost? _host;
    private bool _stopped;
    /// <summary>The synchronous database calls that began on the tick: any of them fails the test when the server is disposed</summary>
    internal System.Collections.Concurrent.ConcurrentQueue<string> SyncDatabaseCalls { get; } = new();

    public IServiceProvider Services => _host?.Services ?? throw new InvalidOperationException("Not started");
    public IPEndPoint Auth { get; private set; } = null!;
    public IPEndPoint Game { get; private set; } = null!;
    public IWorld World => Services.GetRequiredService<IWorld>();

    /// <summary>Picks the ports of each start attempt; tests replace it to take a port before the server binds it</summary>
    internal Func<(ushort Auth, ushort Game)> FreePorts { get; init; } = GetFreePorts;

    /// <summary>Holds the auth's bind this long into its ExecuteAsync, so it comes after StartAsync returned on every
    /// OS (as the .NET 10 BackgroundService runs it in CI): a test of the start retry</summary>
    internal TimeSpan AuthBindDelay { get; init; }

    /// <summary>Applied to the hosting options of each mode (auth, game), e.g. a short idle timeout</summary>
    internal Action<string, HostingOptions> Hosting { get; init; } = (_, _) => { };

    /// <summary>The <c>mob_drop_item.txt</c> of this server</summary>
    internal string MobDrops { get; init; } = MobDropItems;

    /// <summary>Rows of the skill table that replace the row of the same skill number (a skill as it is in the data, not as the shared table has it)</summary>
    internal string[] SkillRows { get; init; } = [];

    /// <summary>The name of the map over the start: a village of another empire is the same place with another name</summary>
    internal string StartMap { get; init; } = MapName;

    /// <summary>More files of the data folder (path from it, to content), such as a map's <c>regen.txt</c> or <c>group.txt</c></summary>
    internal IReadOnlyDictionary<string, string> DataFiles { get; init; } = new Dictionary<string, string>();

    /// <summary>More maps of this server, as lines of <c>atlasinfo.txt</c>: name, corner x and y, width and height</summary>
    internal string[] MoreMaps { get; init; } = [];

    /// <summary>A data folder with no <c>mob_proto</c></summary>
    internal bool NoMonsters { get; init; }
    /// <summary>The files of <c>dungeons/</c> (name to content): none, as a server with no dungeon</summary>
    internal IReadOnlyDictionary<string, string> Dungeons { get; init; } = new Dictionary<string, string>();

    /// <summary>The files of <c>quests/</c> (name to content): the texts of the quests (QM-10)</summary>
    internal IReadOnlyDictionary<string, string> QuestTexts { get; init; } = new Dictionary<string, string>();

    /// <summary>The text of <c>skill_motions.csv</c>, the realm's optional motion lengths; empty: no file</summary>
    internal string SkillMotions { get; init; } = "";

    /// <summary>Starts without <c>refine_proto.txt</c>: item refining is off (F2-03)</summary>
    internal bool WithoutRefineData { get; init; }

    /// <summary>The text of <c>refine_scrolls.txt</c>; null: the server has no such file</summary>
    public string? RefineScrolls { get; init; }

    /// <summary>Applied to the game options, e.g. the chat limits back on</summary>
    internal static readonly (uint Second, uint First)[] ShippedKinds = [(171, 101), (172, 102), (173, 103), (174, 104), (175, 105), (176, 106), (177, 107), (179, 109)];

    internal Action<GameOptions> GameSettings { get; init; } = _ => { };

    /// <summary><c>Game:Belts:Enabled</c>, and the two belts of the seed marked as the loader of the item table then marks them</summary>
    internal bool Belts { get; init; }

    /// <summary>Belts of grade 0 (no cell) and grade 4 (six cells), as the item table has them</summary>
    public const uint PlainBelt = 18000, Belt = 18009;

    /// <summary>Extra configuration values, e.g. the management API's address and credentials</summary>
    /// <summary>Maps of the atlas that another core holds: this process has a <c>RemoteMap</c> for each</summary>
    internal IReadOnlyList<string> RemoteMaps { get; init; } = [];

    /// <summary>NPCs of the realm that the seed has not (a quest names them and is off without them): each is the wild dog, made an NPC, under this id</summary>
    internal IReadOnlyList<uint> Npcs { get; init; } = [];

    /// <summary>The <c>quiz.json</c> of the data folder, or none</summary>
    internal string? QuizQuestions { get; init; }

    /// <summary>The <c>kingdom-war.json</c> of the data folder, or none</summary>
    internal string? KingdomWar { get; init; }

    /// <summary>The <c>lands.json</c> of the data folder; null: no plot file</summary>
    internal string? Lands { get; init; }

    /// <summary>Monsters the seed has not, each a copy of the wild dog under this id (a quest counts a kind of its own)</summary>
    internal IReadOnlyList<uint> Copies { get; init; } = [];

    /// <summary>A copy (name it in <see cref="Copies"/>) that does not move</summary>
    internal const uint GateMonster = 21_113;

    /// <summary>More rows of the experience table (one number and a line break each), for a test that needs levels beyond the fifth</summary>
    internal string ExtraExperience { get; init; } = "";

    internal IReadOnlyDictionary<string, string?> Configuration { get; init; } = new Dictionary<string, string?>();

    /// <summary>Applied last to the services, e.g. to put a cache that fails or a save that waits in their place</summary>
    internal Action<IServiceCollection> ReplaceServices { get; init; } = _ => { };

    /// <summary>Time from building the host until the game server accepts logins</summary>
    public TimeSpan StartupTime { get; private set; }

    /// <summary>Everything the server logged at Information or above, as "Level Category: message"</summary>
    public IReadOnlyCollection<string> Logs => _logs.Messages;

    public async ValueTask InitializeAsync()
    {
        var stopwatch = Stopwatch.StartNew();

        // Minimal seed, no client data:
        // - one local map over the SHINSOO start (without atlasinfo.txt the default atlas puts this map elsewhere
        //   and a new player never joins the world);
        // - the one-entry protos that Game.Tests reads (Fixtures/), linked into Seed/ by E2E.csproj;
        // - an experience table, without which kills give no XP;
        // - one drop group for the dog (target info).
        await File.WriteAllTextAsync(Path.Combine(_dataDir, "atlasinfo.txt"),
            $"{StartMap} 409600 896000 4 5\n" + string.Concat(RemoteMaps.Select((name, i) => $"{name} {819200 + i * 409600} 896000 4 5\n")) +
            string.Concat(MoreMaps.Select(x => x + "\n")));
        // one town point for every empire, a little before the start: where a restart in town goes (TownX, TownY)
        Directory.CreateDirectory(Path.Combine(_dataDir, "maps", StartMap));
        await File.WriteAllTextAsync(Path.Combine(_dataDir, "maps", StartMap, "Town.txt"), "650 700\n");
        foreach (var (name, content) in DataFiles)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(_dataDir, name))!);
            await File.WriteAllTextAsync(Path.Combine(_dataDir, name), content);
        }

        await File.WriteAllTextAsync(Path.Combine(_dataDir, "exp.csv"), ExperienceTable + ExtraExperience);
        await File.WriteAllTextAsync(Path.Combine(_dataDir, "mob_drop_item.txt"), MobDrops);
        await File.WriteAllTextAsync(Path.Combine(_dataDir, "jewellery_ores.txt"), JewelleryOres);
        await File.WriteAllTextAsync(Path.Combine(_dataDir, "item_attr.txt"), ItemAttr);
        await File.WriteAllTextAsync(Path.Combine(_dataDir, "special_item_group.txt"), SpecialItemGroup);
        if (!WithoutRefineData) await File.WriteAllTextAsync(Path.Combine(_dataDir, "refine_proto.txt"), RefineProto);
        if (RefineScrolls is not null) await File.WriteAllTextAsync(Path.Combine(_dataDir, "refine_scrolls.txt"), RefineScrolls);
        if (QuizQuestions is not null) await File.WriteAllTextAsync(Path.Combine(_dataDir, "quiz.json"), QuizQuestions);
        if (KingdomWar is not null) await File.WriteAllTextAsync(Path.Combine(_dataDir, "kingdom-war.json"), KingdomWar);
        if (Lands is not null) await File.WriteAllTextAsync(Path.Combine(_dataDir, "lands.json"), Lands);
        if (Dungeons.Count > 0)
        {
            Directory.CreateDirectory(Path.Combine(_dataDir, "dungeons"));
            foreach (var (name, content) in Dungeons) await File.WriteAllTextAsync(Path.Combine(_dataDir, "dungeons", name), content);
        }
        if (QuestTexts.Count > 0)
        {
            Directory.CreateDirectory(Path.Combine(_dataDir, "quests", "shipped"));
            // a name that starts with shipped/ is in the folder the server ships (quests/shipped/), the others are the realm's
            foreach (var (name, content) in QuestTexts) await File.WriteAllTextAsync(Path.Combine(_dataDir, "quests", name), content);
        }
        var skillTable = string.Join("", SkillTable.Split('\n', StringSplitOptions.RemoveEmptyEntries).Where(line =>
            !SkillRows.Any(row => row.Split('\t')[0] == line.Split('\t')[0])).Select(line => line + "\n").Concat(SkillRows.Select(row => row + "\n")));
        await File.WriteAllTextAsync(Path.Combine(_dataDir, "skilltable.txt"), skillTable);
        if (SkillMotions.Length > 0) await File.WriteAllTextAsync(Path.Combine(_dataDir, "skill_motions.csv"), SkillMotions);
        foreach (var proto in NoMonsters ? ["item_proto"] : new[] { "item_proto", "mob_proto" })
        {
            File.Copy(Path.Combine(AppContext.BaseDirectory, "Seed", proto), Path.Combine(_dataDir, proto));
        }

        await StartHostAsync();
        StartupTime = stopwatch.Elapsed;
    }

    internal string DatabaseFile => Path.Combine(_dataDir, "database.db");

    /// <summary>Stops the server and starts it again on the same data folder and database. Bots of before are gone with it</summary>
    public async Task RestartAsync()
    {
        await StopHostAsync();
        _host!.Dispose();
        _host = null;
        _sessions.Clear();
        _stopped = false;
        await StartHostAsync();
    }

    /// <summary>
    /// As <see cref="RestartAsync"/> after a killed process: the database is what was committed when this is called, and nothing that the stop
    /// writes afterwards is in it. With <paramref name="keepCache"/> the new server finds the cache as the killed one left it, as a Valkey that
    /// outlives the server: the stop's own releases are not in it. The expiries go on by the real clock
    /// </summary>
    public async Task KillAndRestartAsync(bool keepCache = false)
    {
        _keptCache = keepCache ? CacheStores.Select(CopyOf).ToArray() : null;
        var database = Path.Combine(_dataDir, "database.db");
        var kept = database + ".killed";
        using (var from = new SqliteConnection($"Data Source={database};Pooling=False"))
        using (var to = new SqliteConnection($"Data Source={kept};Pooling=False"))
        {
            await from.OpenAsync();
            await to.OpenAsync();
            from.BackupDatabase(to);
        }

        await StopHostAsync();
        _host!.Dispose(); // first: it lets go of the connections that hold the files
        _host = null;
        // the stop does not wait for everything of a stopped server (the password written anew after a login): under load it still has the file
        var held = Stopwatch.StartNew();
        while (true)
        {
            SqliteConnection.ClearAllPools();
            try
            {
                File.Delete(database + "-wal");
                File.Delete(database + "-shm");
                File.Move(kept, database, overwrite: true);
                break;
            }
            catch (IOException) when (held.Elapsed < StopTimeout)
            {
                await Task.Delay(20);
            }
        }

        _sessions.Clear();
        _stopped = false;
        await StartHostAsync();
    }

    private static readonly CacheStoreType[] CacheStores = [CacheStoreType.SHARED, CacheStoreType.SERVER];
    private Dictionary<string, (object Value, DateTime? Expiry)>[]? _keptCache;

    /// <summary>The entries of the in-memory store and its lock: it has no way of its own to be copied</summary>
    private (Dictionary<string, (object Value, DateTime? Expiry)> Entries, Lock Lock) Store(CacheStoreType type)
    {
        var store = (InMemoryRedisStore)Services.GetRequiredKeyedService<IRedisStore>(type);
        object Field(string name) => typeof(InMemoryRedisStore).GetField(name, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(store)!;
        return ((Dictionary<string, (object Value, DateTime? Expiry)>)Field("_dict"), (Lock)Field("_lock"));
    }

    // ponytail: a list in it is shared with the killed server, not copied
    private Dictionary<string, (object Value, DateTime? Expiry)> CopyOf(CacheStoreType type)
    {
        var (entries, gate) = Store(type);
        lock (gate) return new(entries); // the running server renews on a timer
    }

    /// <summary>Called with the services of a host that is built and not yet started: what another process left in the cache</summary>
    internal Action<IServiceProvider>? BeforeStart { get; init; }

    /// <summary>What <c>RunAsync</c> of the program does with a server that failed after its start: it stops the services, then disposes the host</summary>
    internal async Task EndFailedStartAsync()
    {
        var host = _host!;
        _host = null;
        using var cts = new CancellationTokenSource(StopTimeout);
        try
        {
            await host.WaitForShutdownAsync(cts.Token);
        }
        catch (Exception e) when (e is FatalLoadException || e is AggregateException)
        {
            // the failure of the start, told again by the stop
        }
        finally
        {
            await ((IAsyncDisposable)host).DisposeAsync();
        }
    }

    private async Task StartHostAsync()
    {
        using var cts = new CancellationTokenSource(StartTimeout);
        for (var attempt = 1; ; attempt++)
        {
            var (authPort, gamePort) = _keptCache is null ? FreePorts() : ((ushort)Auth.Port, (ushort)Game.Port); // the same core again, as a deployment
            Auth = new IPEndPoint(IPAddress.Loopback, authPort);
            Game = new IPEndPoint(IPAddress.Loopback, gamePort);
            _host = BuildHost(authPort, gamePort);
            for (var i = 0; i < _keptCache?.Length; i++)
            {
                foreach (var (key, entry) in _keptCache[i]) Store(CacheStores[i]).Entries[key] = entry;
            }
            BeforeStart?.Invoke(_host.Services);
            await SingleHost.MigrateAsync(_host.Services, cts.Token);
            try
            {
                // both servers bind their port in ExecuteAsync, which can run after StartAsync returned (the auth's in
                // CI on Linux, the game's always: after the world is loaded): a taken port shows up while waiting
                await _host.StartAsync(cts.Token);
                await WaitForListeningAsync(auth: true, cts.Token);
                await WaitForListeningAsync(auth: false, cts.Token);
                break;
            }
            catch (Exception e) when (IsAddressInUse(e) && attempt < 6)
            {
                // a free port was taken before the server bound it (by another server or a bot connection
                // of another test class): try again with other ports
                await DiscardFailedHostAsync(cts.Token);
            }
        }

        // the tick thread starts after the game server listens: a test that spawns something at once would run it on its own thread
        // (SimulationThread.RunAsync runs work inline while no tick runs) and race the tick that starts meanwhile
        var simulation = _host!.Services.GetRequiredService<SimulationThread>();
        while (!simulation.IsRunning) await Task.Delay(5, cts.Token);
    }

    /// <summary>
    /// Stops and drops the host of a failed start attempt. Host.StopAsync rethrows the bind error of the failed
    /// BackgroundService, which here is expected and already handled; without the catch the
    /// retry threw that instead of trying other ports. _host goes back to null so DisposeAsync doesn't stop a disposed
    /// host (its servers' CancellationTokenSource is disposed: ObjectDisposedException).
    /// </summary>
    private async Task DiscardFailedHostAsync(CancellationToken cancellationToken)
    {
        var host = _host!;
        _host = null;
        try
        {
            await host.StopAsync(cancellationToken);
        }
        catch (Exception e) when (IsAddressInUse(e) || e is SocketException ||
                                  e is AggregateException { InnerExceptions: var inner } &&
                                  inner.All(x => x is SocketException))
        {
            // the bind error the caller is retrying (alone, or in an AggregateException with other failures)
        }
        finally
        {
            host.Dispose();
        }
    }

    /// <summary>Until the auth (or the game) server listens (IServerBase.Listening); if its ExecuteAsync fails first,
    /// rethrows why. The auth's failed bind went unseen before (CI of #176): its tests then logged into another test
    /// class's server, which had taken the port, and got WRONGPWD</summary>
    private async Task WaitForListeningAsync(bool auth, CancellationToken cancellationToken)
    {
        var server = auth
            ? _host!.Services.GetServices<IHostedService>().OfType<AuthServer>().Single()
            : (BackgroundService)_host!.Services.GetRequiredService<IGameServer>();
        var listening = ((IServerBase)server).Listening.WaitAsync(cancellationToken);
        var first = await Task.WhenAny(listening, server.ExecuteTask ?? listening);
        if (first != listening)
        {
#pragma warning disable VSTHRD003 // the task belongs to the host started above
            await first;
#pragma warning restore VSTHRD003
            // the auth's ExecuteAsync ends once it listens; the game's runs until stopped
            if (!auth) throw new InvalidOperationException("The game server stopped before listening");
        }

        await listening;
    }

    /// <summary>
    /// S2-35: limits no test reaches (some send bursts a player never sends, 30 jumps back to back), so the limiter
    /// still runs in every E2E; PacketLimitTests uses the defaults
    /// </summary>
    private static PacketLimitOptions Unlimited() => new()
    {
        PerSecond = 100_000, CloseAtPerSecond = 1_000_000, PerHeaderPerSecond = 100_000, Headers = []
    };

    private IHost BuildHost(ushort authPort, ushort gamePort)
    {
        // console/file logs only from Error up (the player load logs hundreds of warnings); Logs keeps Information
        var builder = SingleHost.CreateBuilder(["--environment=Development", "--Serilog:MinimumLevel:Default=Error"]);
        // database.db and the game data are read through the content root
        builder.Environment.ContentRootPath = _dataDir;
        // The appsettings.json of Single (copied to bin) also lists b1 and c1; only the maps in atlasinfo.txt
        // are created, so this server hosts a1 alone. Set here so it does not depend on that file.
        // the bots hit every 400 ms with no move before: no budget of swings unless a scenario asks for it (HitBudgetTests)
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?> { ["Game:Battle:HitBudgetSwings"] = "0" });
        // the default list of the single process is a1, b1, c1 (by place): a start on another one of them takes a1's place in it, or the name would be there twice
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["maps:0"] = StartMap,
            ["maps:1"] = StartMap == "metin2_map_b1" ? MapName : "metin2_map_b1",
            ["maps:2"] = StartMap == "metin2_map_c1" ? MapName : "metin2_map_c1",
        });
        builder.Configuration.AddInMemoryCollection(MoreMaps.Select((x, i) => KeyValuePair.Create($"maps:{i + 1}", (string?)x.Split(' ')[0])));
        builder.Configuration.AddInMemoryCollection(Configuration);
        builder.Services.Configure<HostingOptions>(HostingOptions.MODE_GAME, opts =>
        {
            opts.Port = gamePort;
            opts.MaxConnectionsPerIp = 0; // every bot is on 127.0.0.1; a test that wants the limit sets it in Hosting
            // and the refused TokenLogins of some tests count on it: a limit no test reaches, so the count still runs
            opts.MaxLoginFailuresPerIp = 10_000;
            opts.PacketLimits = Unlimited();
            Hosting(HostingOptions.MODE_GAME, opts);
        });
        builder.Services.Configure<HostingOptions>(HostingOptions.MODE_AUTH, opts =>
        {
            opts.Port = authPort;
            opts.MaxConnectionsPerIp = 0;
            opts.MaxLoginFailuresPerIp = 10_000;
            opts.PacketLimits = Unlimited();
            // the tests that prove the way of a take-over wait for the old session to save, however slow the machine is; those that prove the wait set their own
            opts.LoginTakeOverWait = TimeSpan.FromSeconds(10);
            Hosting(HostingOptions.MODE_AUTH, opts);
        });
        builder.Services.Configure<GameOptions>(opts =>
        {
            // SyncAsync's lines come faster than anyone types: a limit no test reaches, so the check still runs
            opts.Chat.FloodLinesPerWindow = 10_000;
            opts.Chat.WhispersPerBurst = 10_000;
            opts.Chat.CommandsPerWindow = 10_000;
            // where a shop may open (ME1) is tested in PrivateShopPlaceTests; the other tests open it anywhere
            opts.PrivateShops.SafeZoneOnly = false;
            opts.PrivateShops.MinLevel = 0;
            opts.PrivateShops.RequiredItem = 0; // the bundle is tested in ClassicBasicsTests
            opts.Storage.OpenFee = 0; // the fee is tested in ClassicBasicsTests
            opts.Storage.ReopenSeconds = 0; // the wait between two openings too
            opts.Restart.EntryProtectSeconds = 0; // the protection of the entry too (the monsters would not see the test bots)
            opts.PrivateShops.MinDistance = 0;
            // Single's settings turn the PvP modes on; the tests of the modes turn them on again (PvpModeTests)
            opts.Pvp.Modes = false;
            // what the appsettings that ship with the server say: the second kinds of the first quests
            foreach (var (second, first) in ShippedKinds) opts.Quests.SameMonster[second] = first;
            // Single's appsettings.json (copied to bin) turns the kit on; the tests start empty-handed, as they always did, and NewCharacterTests sets its own
            opts.NewCharacter.Enabled = false;
            opts.Logout = new() { Seconds = 0, FightSeconds = 0 }; // bots and tests leave at once; LogoutWaitTests sets its own
            opts.Belts.Enabled = Belts;
            GameSettings(opts);
        });
        builder.Logging.AddProvider(_logs);
        if (AuthBindDelay > TimeSpan.Zero)
        {
            builder.Services.Remove(builder.Services.Single(x =>
                x.ServiceType == typeof(IHostedService) && x.ImplementationType == typeof(AuthServer)));
            var delay = AuthBindDelay;
            builder.Services.AddHostedService(provider => ActivatorUtilities.CreateInstance<LateAuthServer>(provider, delay));
        }

        var items = builder.Services.Single(x => x.ServiceType == typeof(IItemManager) && !x.IsKeyedService);
        builder.Services.Remove(items);
        builder.Services.AddSingleton<IItemManager>(provider =>
            new SeedItems((IItemManager)ActivatorUtilities.CreateInstance(provider, items.ImplementationType!), ClawAntiFlags, Belts));
        if (Npcs.Count > 0 || Copies.Count > 0)
        {
            var monsters = builder.Services.Single(x => x.ServiceType == typeof(IMonsterManager) && !x.IsKeyedService);
            builder.Services.Remove(monsters);
            var (npcs, copies) = (Npcs, Copies);
            builder.Services.AddSingleton<IMonsterManager>(provider =>
                new SeedMonsters((IMonsterManager)ActivatorUtilities.CreateInstance(provider, monsters.ImplementationType!), npcs, copies));
        }

        builder.Services.Replace(ServiceDescriptor.Singleton<IPasswordHasher, TestPasswords>());
        builder.Services.AddSingleton<Microsoft.EntityFrameworkCore.Diagnostics.IInterceptor>(provider =>
            new SyncDatabaseOnTheTick(provider.GetRequiredService<SimulationThread>(), SyncDatabaseCalls));
        ReplaceServices(builder.Services);
        var host = builder.Build();
        if (host.Services.GetService<SlowLogins>() is { } logins) logins.Watch = (user, step) => _loginSteps.Enqueue((user, step, DateTime.UtcNow));
        return host;
    }

    /// <summary>The server's monsters plus the NPCs of <see cref="Npcs"/>, the wild dog made an NPC (the seed has none)</summary>
    private sealed class SeedMonsters(IMonsterManager real, IReadOnlyList<uint> npcs, IReadOnlyList<uint> copies) : IMonsterManager, ILoadable
    {
        public Task LoadAsync(CancellationToken token = default) => real.LoadAsync(token);

        public Pallasite.API.Core.Models.MonsterData? GetMonster(uint id)
        {
            if (!npcs.Contains(id) && !copies.Contains(id)) return real.GetMonster(id);
            var proto = new Pallasite.API.Core.Models.MonsterData();
            foreach (var property in typeof(Pallasite.API.Core.Models.MonsterData).GetProperties().Where(p => p is { CanRead: true, CanWrite: true }))
                property.SetValue(proto, property.GetValue(real.GetMonster(WildDog)));
            proto.Id = id;
            if (npcs.Contains(id)) proto.Type = Pallasite.API.Game.Types.Entities.EEntityType.NPC;
            if (id == GateMonster) proto.AiFlag |= Pallasite.API.Game.Types.Monsters.EAiFlags.NO_MOVE;
            if (id == 8002) proto.Type = Pallasite.API.Game.Types.Entities.EEntityType.STONE; // the Combat Metin
            return proto;
        }

        public System.Collections.Immutable.ImmutableArray<Pallasite.API.Core.Models.MonsterData> GetMonsters() => real.GetMonsters();
    }

    /// <summary>The server's item protos plus the ones the tests need beyond the seed (still loaded as ILoadable)</summary>
    private sealed class SeedItems(IItemManager items, uint clawAntiFlags, bool belts) : IItemManager, ILoadable
    {
        private readonly ItemData[] _belts = [.. new[] { (PlainBelt, 0), (Belt, 4) }.Select(b => new ItemData
        {
            Id = b.Item1, Name = "Belt", Size = 1, Type = (byte)EItemType.BELT, Values = [b.Item2, 0, 0, 0, 0, 0],
            WearFlags = ItemManager.WearFlagsOf((byte)EItemType.BELT, 0, belts),
            Applies = [new ItemApplyData { Type = (byte)EApplyType.MAX_HP, Value = 50 }],
        })];

        private static readonly ItemData Stone = new()
        {
            Id = PenetrationStone, Name = "Stone of Penetration+0", Size = 1, Type = (byte)EItemType.METIN,
            WearFlags = (uint)EWearFlags.WEAPON, Values = [0, 0, 0, 0, 0, 3],
            Applies = [new ItemApplyData { Type = (byte)EApplyType.PENETRATE_PCT, Value = 5 }],
        };

        private static readonly ItemData Add = new()
        {
            Id = AddBonus, Name = "Reinforce Item", Size = 1, Type = (byte)EItemType.USE, Subtype = 19,
        };

        private static readonly ItemData SparingScrollProto = new()
        {
            Id = SparingScroll, Name = "Sparing Scroll", Size = 1, Type = (byte)EItemType.USE, Subtype = 8, Values = [511, 0, 0, 3600, 0, 0],
        };

        private static readonly ItemData SparingScrollOwnApplyProto = new()
        {
            Id = SparingScrollOwnApply, Name = "Sparing Scroll X", Size = 1, Type = (byte)EItemType.USE, Subtype = 8, Values = [511, 100, 0, 3600, 0, 0],
        };

        private static readonly ItemData ArmourProto = new()
        {
            Id = Armour, Name = "Plate Armour+0", Size = 2, Type = (byte)EItemType.ARMOR,
            WearFlags = (uint)EWearFlags.BODY, Values = [0, 10, 0, 0, 0, 0],
        };

        private static readonly ItemData BodyCostumeProto = new()
        {
            Id = BodyCostume, Name = "Costume", Size = 2, Type = (byte)EItemType.COSTUME, Values = [0, 0, 0, 40031, 0, 0],
        };

        // REAL_TIME, a day: socket 0 gets its end when the tick first sees it (F2-05)
        private static readonly ItemData TimedCostumeProto = new()
        {
            Id = TimedCostume, Name = "Timed Costume", Size = 2, Type = (byte)EItemType.COSTUME,
            Values = [0, 0, 0, 40031, 0, 0],
            Limits = [new ItemLimitData { Type = (byte)ELimitType.REAL_TIME, Value = 86400 }],
        };

        private static readonly ItemData SashCleanProto = new()
        {
            Id = SashClean, Name = "Certificate of Reversal+", Size = 1, Type = (byte)EItemType.USE, Subtype = 14,
            Values = [7, 0, 0, 0, 0, 0],
        };

        private static readonly ItemData SashProto = new()
        {
            Id = Sash, Name = "Sash", Size = 1, Type = (byte)EItemType.COSTUME,
            Subtype = (byte)EItemSubtype.COSTUME_SASH, Values = [4, 0, 0, 0, 0, 0],
        };

        private static readonly ItemData StatResetProto = new()
        {
            Id = StatReset, Name = "Stat Reset", Size = 1, Type = (byte)EItemType.USE, Subtype = 10,
        };

        private static readonly ItemData BootsProto = new()
        {
            Id = Boots, Name = "Leather Shoes", Size = 2, Type = (byte)EItemType.ARMOR, Subtype = 4,
            WearFlags = (uint)EWearFlags.SHOES, Values = [0, 0, 0, 0, 0, 0],
        };

        private static readonly ItemData BowProto = new()
        {
            Id = Bow, Name = "Bow+0", Size = 2, Type = (byte)EItemType.WEAPON, Subtype = (byte)EWeaponType.BOW,
            WearFlags = (uint)EWearFlags.WEAPON, Values = [0, 0, 0, 15, 19, 0],
        };

        private static readonly ItemData ArrowsProto = new()
        {
            Id = Arrows, Name = "Arrow", Size = 1, Type = (byte)EItemType.WEAPON, Subtype = (byte)EWeaponType.ARROW,
            Flags = 1 << 2, WearFlags = (uint)EWearFlags.ARROW, Values = [0, 0, 0, 3, 0, 0], // stacks, as the real arrows do
        };

        private static readonly ItemData CapeProto = new()
        {
            Id = 70038, Name = "Cape of Valor", Size = 1, Type = (byte)EItemType.USE, Subtype = 0, Flags = 1 << 2,
            Values = [0, 0, 0, 0, 0, 0],
        };

        private static readonly ItemData RedFireworkProto = Stackable(UseProto(RedFirework, 10));

        private static readonly ItemData SpeedPotionProto = new()
        {
            Id = SpeedPotion, Name = "Purple Potion(L)", Size = 1, Type = (byte)EItemType.USE, Subtype = 7,
            Values = [(int)EApplyType.MOV_SPEED, 600, 40, 0, 0, 0],
        };

        private static readonly ItemData NoDropItemProto = new()
        {
            Id = NoDropItem, Name = "No Drop", Size = 1, Type = (byte)EItemType.USE, Subtype = 10, AntiFlags = (uint)EAntiFlags.DROP,
        };

        private static readonly ItemData NoGiveItemProto = new()
        {
            Id = NoGiveItem, Name = "No Give", Size = 1, Type = (byte)EItemType.USE, Subtype = 10, AntiFlags = (uint)EAntiFlags.GIVE,
        };

        private static ItemData UseProto(uint id, byte subtype, params int[] values) => new()
        {
            Id = id, Name = $"Use {id}", Size = 1, Type = (byte)EItemType.USE, Subtype = subtype, Values = [.. values, .. new int[6 - values.Length]],
        };

        private static readonly ItemData StrengthFoodProto = UseProto(StrengthFood, 7, (int)EApplyType.STR, 600, 10);
        private static readonly ItemData ExperiencePotionProto = UseProto(ExperiencePotion, 8, 510, (int)EApplyType.MALL_EXP_BONUS, 50, 1800);
        private static readonly ItemData TownScrollProto = UseProto(TownScroll, 1, 1);
        private static readonly ItemData ReturnScrollProto = Stackable(UseProto(ReturnScroll, 1, 2)); // it stacks, until it has a mark
        private static readonly ItemData PolymorphBallProto = new() { Id = PolymorphBall, Name = "Polymorph ball", Size = 1, Type = (byte)EItemType.POLYMORPH, Values = new int[6] };
        private static ItemData Stackable(ItemData proto) { proto.Flags = 1 << 2; return proto; }
        private static readonly ItemData CastSpeedDrinkProto = UseProto(CastSpeedDrink, 7, (int)EApplyType.CAST_SPEED, 600, 20);
        private static readonly ItemData UselessItemProto = UseProto(UselessItem, 10);
        private static readonly ItemData HastePotionProto = UseProto(HastePotion, 8, 510, (int)EApplyType.CAST_SPEED, 20, 1800);
        private static readonly ItemData AntidotePerchProto = UseProto(AntidotePerch, 12);
        private static readonly ItemData StoneHandbookProto = UseProto(StoneHandbook, 17);
        private static ItemData Elixir(uint id) => UseProto(id, 10, 100); // a charge small enough to run out
        private static readonly ItemData ExtractionScrollProto = UseProto(ExtractionScroll, 14, 3);
        private static readonly ItemData CorrectionScrollProto = UseProto(CorrectionScroll, 10);
        private static ItemData Fish(uint id) => new() { Id = id, Name = $"Fish {id}", Size = 1, Type = 6 }; // no values in the item table
        private static readonly ItemData HorseSealProto = UseProto(HorseSeal, 10);
        private static readonly ItemData HorseHayProto = UseProto(HorseHay, 10);
        private static readonly ItemData HorseMedalProto = UseProto(HorseMedal, 10);
        private static readonly ItemData HorseBookProto = UseProto(HorseBook, 10);
        private static readonly ItemData MilitaryBookProto = UseProto(MilitaryBook, 10);
        private static readonly ItemData RidingManualProto = UseProto(RidingManual, 10);
        private static readonly ItemData HorseCarrotProto = UseProto(HorseCarrot, 10);
        private static readonly ItemData HorseHerbProto = UseProto(HorseHerb, 10);
        private static ItemData SpecialProto(uint id) => new() { Id = id, Name = "Special", Size = 1, Type = (byte)EItemType.UNIQUE, WearFlags = (uint)EWearFlags.UNIQUE, Values = new int[6] };
        private static readonly ItemData HalvingCharmProto = SpecialProto(HalvingCharm), FasterRankRingProto = SpecialProto(FasterRankRing), ExperienceRingProto = SpecialProto(ExperienceRing), ExperienceMedalProto = SpecialProto(ExperienceMedal), LoveAmuletProto = SpecialProto(LoveAmulet);
        private static readonly ItemData FugitiveCapeProto = new() { Id = FugitiveCape, Name = "Cape", Size = 1, Type = (byte)EItemType.UNIQUE, WearFlags = (uint)EWearFlags.UNIQUE, Values = [240, 0, 0, 0, 0, 0] };
        private static readonly ItemData TimedFeatherProto = new() { Id = TimedFeather, Name = "Feather", Size = 1, Type = (byte)EItemType.UNIQUE, WearFlags = (uint)EWearFlags.UNIQUE, Values = [30, 0, 0, 0, 0, 0] };

        private static readonly ItemData RedPotionProto = new()
        {
            Id = RedPotion, Name = "Red Potion", Size = 1, Type = (byte)EItemType.USE, Subtype = 0,
            Values = [300, 0, 0, 0, 0, 0],
        };

        private static readonly ItemData[] FishingRodProtos = [.. new[] { FishingRod1, FishingRod2, FishingRod3 }.Select(id => new ItemData
        {
            Id = id, Name = "Fishing Rod " + id, Size = 3, Type = (byte)EItemType.ROD, Subtype = 0, WearFlags = (uint)EWearFlags.WEAPON,
            Values = [0, 0, 0, 0, 0, 0],
        })];

        private static readonly ItemData[] PickaxeProtos = [.. Enumerable.Range(0, 10).Select(i => new ItemData
        {
            Id = Pickaxe0 + (uint)i, Name = "Pickaxe +" + i, Size = 3, Type = (byte)EItemType.PICK, Subtype = 0, WearFlags = (uint)EWearFlags.WEAPON,
            Values = [0, 0, 0, 0, 0, 0],
        })];

        private static readonly ItemData RawOreProto = new() { Id = RawOre, Name = "Raw Ore", Size = 1, Type = (byte)EItemType.USE, Subtype = 0, Flags = 1 << 2 };
        private static readonly ItemData RefinedOreProto = new() { Id = RefinedOre, Name = "Refined Ore", Size = 1, Type = (byte)EItemType.USE, Subtype = 0, Flags = 1 << 2 };
        private static readonly ItemData RawOre2Proto = new() { Id = RawOre2, Name = "Raw Ore 2", Size = 1, Type = (byte)EItemType.USE, Subtype = 0, Flags = 1 << 2 };
        private static readonly ItemData RefinedOre2Proto = new() { Id = RefinedOre2, Name = "Refined Ore 2", Size = 1, Type = (byte)EItemType.USE, Subtype = 0, Flags = 1 << 2 };
        private static ItemData BioProto(uint id) => new() { Id = id, Name = "Bio " + id, TranslatedName = "Bio " + id, Size = 1, Type = (byte)EItemType.USE, Subtype = 0, Flags = 1 << 2, AntiFlags = (uint)(EAntiFlags.GIVE | EAntiFlags.SELL | EAntiFlags.SAFEBOX | EAntiFlags.MYSHOP) }; // what a quest drops is bound
        private static readonly ItemData BioPiece1Proto = BioProto(BioPiece1), BioStone1Proto = BioProto(BioStone1), BioBox1Proto = BioProto(BioBox1), BioElixirProto = BioProto(BioElixir), BioPiece2Proto = BioProto(BioPiece2), BioStone2Proto = BioProto(BioStone2);
        private static readonly ItemData SpiritStoneProto = new() { Id = SpiritStone, Name = "Spirit Stone", Size = 1, Type = (byte)EItemType.USE, Subtype = 0, Flags = 1 << 2 };

        private static readonly ItemData FishingBaitProto = new()
        {
            Id = FishingBait, Name = "Fishing Bait", Size = 1, Type = (byte)EItemType.USE, Subtype = 0, Flags = 1 << 2,
        };

        private static readonly ItemData PerchProto = new()
        {
            Id = Perch, Name = "Perch", Size = 1, Type = (byte)EItemType.USE, Subtype = 0, Flags = 1 << 2,
        };

        private static readonly ItemData GrilledPerchProto = new() { Id = GrilledPerch, Name = "Grilled Perch", Size = 1, Type = (byte)EItemType.USE, Subtype = 0, Flags = 1 << 2 };
        private static readonly ItemData GrilledTroutProto = new() { Id = GrilledTrout, Name = "Grilled Trout", Size = 1, Type = (byte)EItemType.USE, Subtype = 0 };
        private static readonly ItemData FishingMarbleProto = new() { Id = FishingMarble, Name = "Fishing Marble", Size = 1, Type = (byte)EItemType.USE, Subtype = 0 };
        private static readonly ItemData FishingBookProto = SpecialProto(FishingBook);
        private static readonly ItemData CampfireProto = new() { Id = CampfireItem, Name = "Campfire", Size = 1, Type = (byte)EItemType.USE, Subtype = 0, Flags = 1 << 2 };

        private static readonly ItemData StackPotionProto = new()
        {
            Id = StackPotion, Name = "Stack Potion", Size = 1, Type = (byte)EItemType.USE, Subtype = 0, Flags = 1 << 2,
            Values = [300, 0, 0, 0, 0, 0],
        };

        private static readonly ItemData[] QuestWeaponProtos = [.. QuestWeapons.Select(id => new ItemData
        {
            Id = id, Name = "Test Weapon " + id, Size = 2, Type = (byte)EItemType.WEAPON, Subtype = 0,
            WearFlags = (uint)EWearFlags.WEAPON, Values = [0, 0, 0, 15, 19, 0],
        })];

        private static readonly ItemData[] HelmetProtos = [.. Helmets.Select(id => new ItemData
        {
            Id = id, Name = "투구 " + id, TranslatedName = "Test Helmet " + id, Size = 2, Type = (byte)EItemType.ARMOR, Subtype = 1,
            WearFlags = (uint)EWearFlags.HEAD, Values = [0, 0, 0, 0, 0, 0],
        })];

        // one per server: the server binds what a quest drops by setting flags on the item of its table, and a test must not leak them to the next
        private readonly ItemData _claw = new()
        {
            Id = QuestClaw, Name = "Wolf Claw", Size = 1, Type = (byte)EItemType.USE, Subtype = 0, Flags = 1 << 2,
            AntiFlags = clawAntiFlags, Values = [0, 0, 0, 0, 0, 0],
        };

        private static readonly ItemData NewcomerPotionProto = new()
        {
            Id = NewcomerPotion, Name = "Red Potion(P)", Size = 1, Type = (byte)EItemType.USE, Subtype = 0, Flags = 1 << 2,
            Values = [100, 0, 0, 0, 0, 0],
        };

        private static readonly ItemData BluePotionProto = new()
        {
            Id = 27004, Name = "Blue Potion(P)", Size = 1, Type = (byte)EItemType.USE, Subtype = 0, Flags = 1 << 2,
            Values = [0, 100, 0, 0, 0, 0],
        };

        private static readonly ItemData RedPotionMProto = new()
        {
            Id = 27002, Name = "Red Potion(M)", Size = 1, Type = (byte)EItemType.USE, Subtype = 0, Flags = 1 << 2,
            Values = [100, 0, 0, 0, 0, 0],
        };

        private static readonly ItemData BluePotionMProto = new()
        {
            Id = 27005, Name = "Blue Potion(M)", Size = 1, Type = (byte)EItemType.USE, Subtype = 0, Flags = 1 << 2,
            Values = [0, 100, 0, 0, 0, 0],
        };

        private static readonly ItemData GoldChestProto = Stackable(new() { Id = GoldChest, Name = "Gold Chest", Size = 1, Type = (byte)EItemType.TREASURE_BOX, Values = [1, 0, 0, 0, 0, 0] });
        private static readonly ItemData SilverChestProto = Stackable(new() { Id = SilverChest, Name = "Silver Chest", Size = 1, Type = (byte)EItemType.TREASURE_BOX, Values = [2, 0, 0, 0, 0, 0] });
        private static readonly ItemData GoldKeyProto = Stackable(new() { Id = GoldKey, Name = "Gold Key", Size = 1, Type = (byte)EItemType.TREASURE_KEY, Values = [1, 0, 0, 0, 0, 0], SellPrice = 1000 });
        private static readonly ItemData SilverKeyProto = Stackable(new() { Id = SilverKey, Name = "Silver Key", Size = 1, Type = (byte)EItemType.TREASURE_KEY, Values = [2, 0, 0, 0, 0, 0] });

        private static readonly ItemData BlankKeyProto = Stackable(new() { Id = BlankKey, Name = "Blank Key", Size = 1, Type = (byte)EItemType.TREASURE_KEY });
        private static readonly ItemData BlankChestProto = Stackable(new() { Id = BlankChest, Name = "Blank Chest", Size = 1, Type = (byte)EItemType.TREASURE_BOX });

        private static readonly ItemData PrizeBoxProto = new()
        {
            Id = PrizeBox, Name = "Prize Box", Size = 1, Type = (byte)EItemType.USE, Subtype = 0,
        };

        private static readonly ItemData QuickPotionProto = new()
        {
            Id = QuickPotion, Name = "Quick Potion", Size = 1, Type = (byte)EItemType.USE, Subtype = 11,
            Values = [100, 0, 0, 0, 0, 0],
        };

        private static readonly ItemData PrismProto = new()
        {
            Id = Prism, Name = "Glass of Insight", TranslatedName = "Vidro da Perspicácia", Size = 1,
        };

        private static ItemData OreUseProto(uint id, byte subtype) => new()
        {
            Id = id, Name = "Ore", Size = 1, Type = (byte)EItemType.USE, Subtype = subtype,
        };

        private static ItemData BraceletProto(uint id) => new()
        {
            Id = id, Name = "Bracelet", Size = 1, Type = (byte)EItemType.ARMOR, WearFlags = (uint)EWearFlags.BRACELET, UpgradeId = id == Bracelet ? BraceletUpgraded : 0, Values = [0, 0, 0, 0, 0, 0],
            Applies =
            [
                new ItemApplyData { Type = (byte)Pallasite.API.Game.Types.Items.EApplyType.MAX_HP, Value = 180 },
                new ItemApplyData { Type = (byte)Pallasite.API.Game.Types.Items.EApplyType.CRITICAL_PCT, Value = 5 },
            ],
        };

        private static readonly ItemData DiamondProto = OreUseProto(Diamond, 20), CopperOreProto = OreUseProto(CopperOre, 21), JadeOreProto = OreUseProto(JadeOre, 21),
            BraceletItemProto = BraceletProto(Bracelet), BraceletUpgradedProto = BraceletProto(BraceletUpgraded),
            MiningGuideProto = new() { Id = MiningGuide, Name = "Mining Guide", Size = 1, Type = (byte)EItemType.USE };

        private static readonly ItemData GrilledSweetfishProto = Stackable(new() { Id = GrilledSweetfish, Name = "Grilled Sweetfish", Size = 1, Type = 6 });
        private static readonly ItemData GrilledGoldfishProto = Stackable(new() { Id = GrilledGoldfish, Name = "Grilled Goldfish", Size = 1, Type = 6 });
        private static readonly ItemData SkillResetDocumentProto = Stackable(new() { Id = SkillResetDocument, Name = "Skill Reset Document", Size = 1, Type = (byte)EItemType.QUEST });

        private static readonly ItemData ZenBeanProto = new()
        {
            Id = ZenBean, Name = "Zen Bean", Size = 1, Type = (byte)EItemType.USE,
        };

        private static readonly ItemData SoulStoneProto = new()
        {
            Id = SoulStone, Name = "Soul Stone", Size = 1, Type = (byte)EItemType.USE,
        };

        private static readonly ItemData[] SupportBooks = [.. Enumerable.Range(0, 6).Select(i => new ItemData
        {
            // the "use" kind, as the item tables give them; the Combo's second book carries a chance of its own
            Id = LeadershipBook + (uint)i, Name = "Support Book", Size = 1, Type = (byte)EItemType.USE, Values = [i == 4 ? 100 : 0, 0, 0, 0, 0, 0],
        })];

        private static readonly ItemData[] LanguageBooks = [.. Enumerable.Range(0, 3).Select(i => new ItemData
        {
            // the "use" kind with the skill's number and a second value, as the item tables give them
            Id = LanguageBook + (uint)i, Name = "Language Book", Size = 1, Type = (byte)EItemType.USE, Values = [126 + i, i == 2 ? 0 : 50, 0, 0, 0, 0], // Jinno's without a chance of its own
        })];

        private static readonly ItemData SkillBookProto = new()
        {
            Id = SkillBook, Name = "Skill Book", Size = 1, Type = (byte)EItemType.SKILLBOOK, Values = [(int)Pallasite.API.Game.Types.Skills.ESkill.THREE_WAY_CUT, 0, 0, 0, 0, 0],
        };

        private static ItemData RefineProtoOf(uint id) => new()
        {
            Id = id, Name = $"Sword+{id - RefineSword}", Size = 1, Type = (byte)EItemType.WEAPON,
            WearFlags = (uint)EWearFlags.WEAPON, UpgradeId = id < RefineSword + 3 ? id + 1 : 0, UpgradeSet = 7,
        };

        private static readonly ItemData[] RefineSwords = [.. Enumerable.Range(0, 4).Select(i => RefineProtoOf(RefineSword + (uint)i))];

        private static readonly ItemData RefineStoneProto = new()
        {
            Id = RefineStone, Name = "Magic Stone", Size = 1, Type = (byte)EItemType.USE,
        };

        private static readonly ItemData PlainMaterialProto = new() { Id = PlainMaterial, Name = "Material", Size = 1, Type = 5 };

        private static readonly ItemData BundleProto = Stackable(UseProto(Bundle, 10));
        private static readonly ItemData SilkBundleProto = UseProto(SilkBundle, 10);
        private static readonly ItemData OtherSilkBundleProto = UseProto(OtherSilkBundle, 10);

        private static readonly ItemData HairStyleProto = new()
        {
            Id = HairStyle, Name = "Hair Style", Size = 1, Type = (byte)EItemType.COSTUME, Subtype = 1, Values = [0, 0, 0, (int)HairStyleShape, 0, 0],
        };

        private static readonly ItemData RefineMaterialProto = new()
        {
            Id = RefineMaterial, Name = "Refine Material", Size = 1, Type = (byte)EItemType.USE,
        };

        private static readonly ItemData FragmentProto = new() { Id = Fragment, Name = "Energy Fragment", Size = 1, Type = (byte)EItemType.USE, Subtype = 10, Flags = 1 << 2 };
        private static readonly ItemData CrystalProto = new() { Id = Crystal, Name = "Energy Crystal", Size = 1, Type = (byte)EItemType.BLEND, Flags = 1 << 2 };
        private static readonly ItemData HerbProto = new() { Id = Herb, Name = "Herb", Size = 1, Type = (byte)EItemType.USE, Subtype = 10, Flags = 1 << 2 };
        private static readonly ItemData LilacProto = new() { Id = Lilac, Name = "Lilac", Size = 1, Type = (byte)EItemType.USE, Subtype = 10, Flags = 1 << 2 };
        private static readonly ItemData BottleProto = new() { Id = Bottle, Name = "Bottle", Size = 1, Type = (byte)EItemType.USE, Subtype = 10, Flags = 1 << 2 };
        private static readonly ItemData DewProto = new() { Id = Dew, Name = "Dew", Size = 1, Type = (byte)EItemType.BLEND, Flags = 1 << 2 };
        private static readonly ItemData JuiceProto = Drunk(Juice, "Juice", EApplyType.MOV_SPEED, 15, 0);
        private static readonly ItemData WaterProto = Drunk(Water, "Water", EApplyType.PENETRATE_PCT, 10, 32);

        private static ItemData Drunk(uint id, string name, EApplyType apply, int value, uint level) => new()
        {
            Id = id, Name = name, Size = 1, Type = (byte)EItemType.USE, Subtype = 7, Flags = 1 << 2, Values = [(int)apply, 180, value, 0, 0, 0],
            Limits = level == 0 ? [] : [new ItemLimitData { Type = (byte)ELimitType.LEVEL, Value = level }],
        };

        private static readonly ItemData Sword50Proto = LevelSword(Sword50, 50);
        private static readonly ItemData Sword34Proto = LevelSword(Sword34, 34);
        private static readonly ItemData Sword55Proto = LevelSword(Sword55, 55);

        private static ItemData LevelSword(uint id, uint level) => new()
        {
            Id = id, Name = $"Sword of {level}", Size = 1, Type = (byte)EItemType.WEAPON, WearFlags = (uint)EWearFlags.WEAPON, Values = new int[6],
            Limits = [new ItemLimitData { Type = (byte)ELimitType.LEVEL, Value = level }],
        };

        public ItemData? GetItem(uint id) => id is >= LanguageBook and < LanguageBook + 3 ? LanguageBooks[id - LanguageBook] : id is >= LeadershipBook and < LeadershipBook + 6 ? SupportBooks[id - LeadershipBook] : Array.IndexOf(QuestWeapons, id) is var w and >= 0 ? QuestWeaponProtos[w] : Array.IndexOf(Helmets, id) is var h and >= 0 ? HelmetProtos[h] : id == RefineMaterial ? RefineMaterialProto : id is >= Pickaxe0 and < Pickaxe0 + 10 ? PickaxeProtos[id - Pickaxe0] : id is >= RefineSword and <= RefineSword + 3 ? RefineSwords[id - RefineSword] : id switch
        {
            Herb => HerbProto, Lilac => LilacProto, Bottle => BottleProto, Juice => JuiceProto, Water => WaterProto, Dew => DewProto,
            HairStyle => HairStyleProto, >= 70201 and <= 70206 => Stackable(UseProto(id, 10)), Bundle => BundleProto, SilkBundle => SilkBundleProto, OtherSilkBundle => OtherSilkBundleProto, PlainMaterial => PlainMaterialProto, Diamond => DiamondProto, CopperOre => CopperOreProto, JadeOre => JadeOreProto, Bracelet => BraceletItemProto, BraceletUpgraded => BraceletUpgradedProto, MiningGuide => MiningGuideProto,
            Fragment => FragmentProto, Crystal => CrystalProto, Sword50 => Sword50Proto, Sword34 => Sword34Proto, Sword55 => Sword55Proto,
            RefineStone => RefineStoneProto, Prism => PrismProto, Boots => BootsProto, SoulStone => SoulStoneProto, ZenBean => ZenBeanProto, GrilledSweetfish => GrilledSweetfishProto, GrilledGoldfish => GrilledGoldfishProto, SkillResetDocument => SkillResetDocumentProto, SkillBook => SkillBookProto,
            Bow => BowProto, Arrows => ArrowsProto, 70038 => CapeProto,
            PenetrationStone => Stone, AddBonus => Add, SparingScroll => SparingScrollProto, SparingScrollOwnApply => SparingScrollOwnApplyProto, Armour => ArmourProto, BodyCostume => BodyCostumeProto,
            TimedCostume => TimedCostumeProto,
            Sash => SashProto, SashClean => SashCleanProto, StatReset => StatResetProto,
            BioPiece1 => BioPiece1Proto, BioStone1 => BioStone1Proto, BioBox1 => BioBox1Proto, BioElixir => BioElixirProto, BioPiece2 => BioPiece2Proto, BioStone2 => BioStone2Proto,
            RawOre2 => RawOre2Proto, RefinedOre2 => RefinedOre2Proto, RawOre => RawOreProto, RefinedOre => RefinedOreProto, SpiritStone => SpiritStoneProto,
            FishingRod1 => FishingRodProtos[0], FishingRod2 => FishingRodProtos[1], FishingRod3 => FishingRodProtos[2], FishingBait => FishingBaitProto, Perch => PerchProto, GrilledPerch => GrilledPerchProto, GrilledTrout => GrilledTroutProto, FishingMarble => FishingMarbleProto, FishingBook => FishingBookProto, CampfireItem => CampfireProto,
            SpeedPotion => SpeedPotionProto, RedPotion => RedPotionProto, QuickPotion => QuickPotionProto, StackPotion => StackPotionProto,
            DamageSword => new() { Id = DamageSword, Name = "Damage Sword", TranslatedName = "Damage Sword", Size = 2, Type = (byte)EItemType.WEAPON, WearFlags = (uint)EWearFlags.WEAPON, Values = [0, 0, 0, 10, 20, 0] },
            PrizeBox => PrizeBoxProto, GoldChest => GoldChestProto, SilverChest => SilverChestProto, GoldKey => GoldKeyProto, SilverKey => SilverKeyProto, BlankKey => BlankKeyProto, BlankChest => BlankChestProto, 27004 => BluePotionProto, 27002 => RedPotionMProto, 27005 => BluePotionMProto, NoDropItem => NoDropItemProto, NoGiveItem => NoGiveItemProto,
            QuestClaw => _claw, NewcomerPotion => NewcomerPotionProto, RedFirework => RedFireworkProto,
            StrengthFood => StrengthFoodProto, ExperiencePotion => ExperiencePotionProto, TownScroll => TownScrollProto, ReturnScroll => ReturnScrollProto, PolymorphBall => PolymorphBallProto,
            ThiefGloves => SpecialProto(id), LeaderBook => SpecialProto(id), GoddessTear => SpecialProto(id), LucyRing => SpecialProto(id), ClassicExperienceRing => SpecialProto(id), FugitiveCape => FugitiveCapeProto,
            WhiteFlag => new() { Id = id, Name = "Flag", Size = 1, Type = (byte)EItemType.USE, Subtype = 10, Values = [60, 10, 0, 0, 0, 0] },
            ForgettingBook => new() { Id = id, Name = "Forgetting", Size = 1, Type = (byte)EItemType.SKILLFORGET, Values = new int[6] },
            HalvingCharm => HalvingCharmProto, FasterRankRing => FasterRankRingProto, ExperienceRing => ExperienceRingProto, ExperienceMedal => ExperienceMedalProto, LoveAmulet => LoveAmuletProto, TimedFeather => TimedFeatherProto,
            CastSpeedDrink => CastSpeedDrinkProto, UselessItem => UselessItemProto, HastePotion => HastePotionProto, AntidotePerch => AntidotePerchProto, StoneHandbook => StoneHandbookProto, GrilledSmelt or GrilledShiri or GrilledMirrorCarp => Fish(id), ExtractionScroll => ExtractionScrollProto, CorrectionScroll => CorrectionScrollProto, ShopCorrection => UseProto(id, 10), StoneBag => UseProto(id, 9), BigFirecracker or Goodies or WarmWine => UseProto(id, 10), HidingFish => UseProto(id, 13), StoneCompass or ColourlessRocket or KeptTrinket or SpouseCharm => UseProto(id, 10), FruitOfLife or ShopFruit => UseProto(id, 10, 2000, 8), HorseCallBook => UseProto(id, 10, 131, 50), PolymorphBook => UseProto(id, 10, 0, 20, 80, 15), EmptyPolymorphBook => UseProto(id, 10), SunElixir or SunElixirMedium => Elixir(id), SunElixirLargest => Stackable(Elixir(id)), SunElixirNoCharge => UseProto(id, 10, 0), HorseSeal => HorseSealProto, HorseMedal => HorseMedalProto, HorseBook => HorseBookProto, MilitaryBook => MilitaryBookProto, RidingManual => RidingManualProto, HorseHay => HorseHayProto, HorseCarrot => HorseCarrotProto, HorseHerb => HorseHerbProto,
            PlainBelt => _belts[0], Belt => _belts[1],
            LycanClaw => new() { Id = id, Name = "Test Claw", Size = 2, Type = (byte)EItemType.WEAPON, Subtype = (byte)EWeaponType.CLAW, WearFlags = (uint)EWearFlags.WEAPON, Values = [0, 0, 0, 13, 15, 0] },
            LycanArmour => new()
            {
                Id = id, Name = "Test Lycan Armour", Size = 2, Type = (byte)EItemType.ARMOR, Subtype = 0, WearFlags = (uint)EWearFlags.BODY, Values = new int[6],
                AntiFlags = (uint)(EAntiFlags.WARRIOR | EAntiFlags.ASSASSIN | EAntiFlags.SURA | EAntiFlags.SHAMAN | EAntiFlags.LYCAN),
                Applies = [new() { Type = (byte)EApplyType.BLEEDING_PCT, Value = 100 }],
            },
            LycanBaneHelmet => new()
            {
                Id = id, Name = "Test Bane Helmet", Size = 2, Type = (byte)EItemType.ARMOR, Subtype = 1, WearFlags = (uint)EWearFlags.HEAD, Values = new int[6],
                Applies = [new() { Type = (byte)EApplyType.ATTACK_BONUS_LYCAN, Value = 50 }, new() { Type = (byte)EApplyType.RESIST_CLAW, Value = 20 }, new() { Type = (byte)EApplyType.RESIST_LYCAN, Value = 10 }],
            },
            _ => items.GetItem(id),
        };

        public bool TryGetItem(uint id, [NotNullWhen(true)] out ItemData? itemData)
        {
            itemData = GetItem(id);
            return itemData is not null;
        }

        public ItemData? GetItemByName(ReadOnlySpan<char> name) => items.GetItemByName(name);
        public async Task LoadAsync(CancellationToken token = default)
        {
            await items.LoadAsync(token);
            items.GetItem(Sword)!.MagicItemPercentage = 0; // no bonus by chance in the tests: who wants one sets the percentage
        }
        public ItemInstance CreateItem(ItemData proto, byte count = 1) => items.CreateItem(proto, count);
    }

    /// <summary>Creates an auth account with <see cref="Password"/></summary>
    public async Task CreateAccountAsync(string username)
    {
        using var scope = Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<IAccountManager>()
            .CreateAsync(username, Password, $"{username}@e2e.test", "1234567");
    }

    /// <summary>
    /// Logs in (creating the account the first time), creates or selects the character and enters the game.
    /// Returns once the player is in the world: the server sends <see cref="SkillLevels"/> after
    /// <c>IWorld.SpawnEntity</c> (<c>EnterGameHandler</c>), whereas <c>GcPhase(GAME)</c> comes before it.
    /// </summary>
    public async Task<(HeadlessClient Bot, Character Character)> EnterGameAsync(string username,
        string characterName, CancellationToken cancellationToken,
        EPlayerClassGendered job = EPlayerClassGendered.SURA_MALE)
    {
        using (var scope = Services.CreateScope())
        {
            if (await scope.ServiceProvider.GetRequiredService<IAccountManager>().FindByNameAsync(username) is null)
            {
                await CreateAccountAsync(username);
            }
        }

        // back with an account whose client the test closed: the login waits for that session to end
        if (_sessions.TryGetValue(username, out var last) && last.Bot.IsDisposed)
        {
            await WaitForTheSessionToEndAsync(username, cancellationToken);
        }

        HeadlessClient bot;
        try
        {
            bot = await HeadlessClient.ConnectAsync(Auth, Game, username, Password,
                cancellationToken: cancellationToken);
        }
        catch (TimeoutException e)
        {
            throw new TimeoutException($"{e.Message}{Environment.NewLine}{WhereTheLoginStood(username)}", e);
        }

        try
        {
            var character = await bot.CreateOrSelectCharacterAsync(characterName, job,
                cancellationToken);
            await bot.EnterGameAsync(cancellationToken);
            await bot.WaitForAsync<SkillLevels>(null, HeadlessClient.DefaultTimeout, cancellationToken);
            _sessions[username] = (bot, (Connection)Player(characterName).Connection);
            return (bot, character);
        }
        catch
        {
            await bot.DisposeAsync();
            throw;
        }
    }

    /// <summary>
    /// What a login that got no answer in time says with its failure: the queue of the password checks, the thread pool, the steps of
    /// the logins of that name and the server's last lines
    /// </summary>
    internal string WhereTheLoginStood(string username)
    {
        var text = new System.Text.StringBuilder();
        var now = DateTime.UtcNow;
        var (waiting, running) = Services.GetRequiredService<PasswordChecks>().Snapshot();
        ThreadPool.GetMinThreads(out var workers, out var io);
        text.AppendLine(CultureInfo.InvariantCulture, $"At {now:HH:mm:ss.fff}. Password checks: {waiting} wait, {running.Count} run, for {string.Join(", ", running.Select(x => $"{x.TotalMilliseconds:0} ms"))}");
        text.AppendLine(CultureInfo.InvariantCulture, $"Thread pool: {ThreadPool.ThreadCount} threads, {ThreadPool.PendingWorkItemCount} items pending, minimum {workers} workers and {io} for I/O");
        text.AppendLine(CultureInfo.InvariantCulture, $"Steps of the logins of {username}:");
        foreach (var (_, step, at) in _loginSteps.Where(x => x.User == username)) text.AppendLine(CultureInfo.InvariantCulture, $"  {at:HH:mm:ss.fff} {step}");
        text.AppendLine("The server's last lines:");
        foreach (var line in Logs.TakeLast(30)) text.AppendLine(CultureInfo.InvariantCulture, $"  {line}");
        return text.ToString();
    }

    /// <summary>
    /// The bot answers a Warp (<see cref="HeadlessClient.FollowWarpAsync"/>) and the account is now served by the new connection: a later
    /// login of the account waits for the end of that one
    /// </summary>
    public async Task<Warp> FollowWarpAsync(string username, HeadlessClient bot, string characterName, CancellationToken cancellationToken,
        TimeSpan? timeout = null)
    {
        ArgumentNullException.ThrowIfNull(bot);
        var warp = await bot.FollowWarpAsync(timeout ?? HeadlessClient.DefaultTimeout, cancellationToken);
        await WaitOnTheTickAsync(() => World.GetPlayer(characterName) is not null, "the character back in the world", cancellationToken);
        _sessions[username] = (bot, (Connection)Player(characterName).Connection);
        return warp;
    }

    /// <summary>The last session that <see cref="EnterGameAsync"/> opened for each account</summary>
    private readonly ConcurrentDictionary<string, (HeadlessClient Bot, Connection Connection)> _sessions =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// For a test that logs in again with an account whose client it closed: the server ends that session on its own
    /// time (the logout saves, then the account key goes; half a second when it is the first test of the process), and
    /// until then the login answers ALREADY. <see cref="EnterGameAsync"/> calls it by itself; a login with
    /// <see cref="HeadlessClient.ConnectAsync"/> calls it first.
    /// </summary>
    public async Task WaitForTheSessionToEndAsync(string username, CancellationToken cancellationToken)
    {
        if (_sessions.TryGetValue(username, out var last))
        {
            // the close ends after the session: the save, the account key, the connection taken off the server
            await last.Connection.Closing.WaitAsync(ConditionTimeout, cancellationToken);
            return;
        }

        Guid account;
        using (var scope = Services.CreateScope())
        {
            account = (await scope.ServiceProvider.GetRequiredService<IAccountManager>().FindByNameAsync(username))?.Id ??
                      throw new InvalidOperationException($"no account {username}");
        }

        var shared = Services.GetRequiredService<ICacheManager>().Shared;
        await WaitUntilAsync(async () => await shared.ExistsAsync($"account:token:{account}") == 0,
            $"the session of {username} ended", cancellationToken);
    }

    /// <summary>
    /// The experience on the bot's bar after a kill: a kill sends it alone (CharacterPointChange), not all the points,
    /// unless it passes a quarter of a level
    /// </summary>
    public static async Task<uint> WaitForExperienceAsync(HeadlessClient bot, TimeSpan timeout, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(bot);
        return (uint)(await bot.WaitForAsync<CharacterPointChange>(p => p.Type == (byte)EPoint.EXPERIENCE && p.Value > 0,
            timeout, ct)).Value;
    }

    /// <summary>
    /// The kill of the E2E: hits <paramref name="monster"/> (at the bot's <see cref="HeadlessClient.AttackInterval"/>,
    /// timed from the server's reply) until the damage adds up to its HP, then waits for its death. A hit the server
    /// refuses gets no DamageInfo: the timeout then says where both were, to tell a hit out of reach (300) from the
    /// rest.
    /// </summary>
    public static async Task KillAsync(HeadlessClient bot, IPlayerEntity player, MonsterEntity monster,
        CancellationToken ct, int damageSoFar = 0)
    {
        ArgumentNullException.ThrowIfNull(bot);
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(monster);
        for (var hits = 0; damageSoFar < monster.Proto.Hp; hits++)
        {
            if (hits >= 300) throw new InvalidOperationException($"{hits} hits did not kill {monster.Vid}");
            try
            {
                damageSoFar += (await bot.AttackAsync(monster.Vid, ct)).Damage;
            }
            catch (TimeoutException e)
            {
                throw new TimeoutException(
                    $"Hit {hits} on {monster.Vid} got no DamageInfo: the monster (dead {monster.Dead}, HP " +
                    $"{monster.Health}) at {monster.PositionX},{monster.PositionY}, the player (dead {player.Dead}) " +
                    $"at {player.PositionX},{player.PositionY}", e);
            }
        }

        await bot.WaitForAsync<CharacterDead>(d => d.Vid == monster.Vid, HeadlessClient.DefaultTimeout, ct);
    }

    /// <summary>The online player called <paramref name="name"/></summary>
    public IPlayerEntity Player(string name) =>
        World.GetPlayer(name) ?? throw new InvalidOperationException($"{name} is not online");

    /// <summary>
    /// Changes the world on the tick, as the server does (S1-60): an entity in the world changed from the test's
    /// thread fails the debug check (SimulationThread.AssertTick), and races with the tick in Release
    /// </summary>
    public Task OnTheTickAsync(Action change)
    {
        ArgumentNullException.ThrowIfNull(change);
        return OnTheTickAsync(() =>
        {
            change();
            return Task.CompletedTask;
        });
    }

    /// <summary>
    /// What <paramref name="read"/> sees on the tick. A list of the world (bag, affects, party, entities nearby) walked from the test's thread
    /// while the tick changes it throws "Collection was modified": walk it here, and take a copy out if it is needed outside
    /// </summary>
    public async Task<T> ReadAsync<T>(Func<T> read)
    {
        ArgumentNullException.ThrowIfNull(read);
        var seen = default(T)!;
        await OnTheTickAsync(() => { seen = read(); });
        return seen;
    }

    /// <summary><see cref="WaitUntilAsync(Func{Task{bool}}, string, CancellationToken)"/> with the condition read on the tick</summary>
    public Task WaitOnTheTickAsync(Func<bool> condition, string what, CancellationToken cancellationToken) =>
        WaitUntilAsync(() => ReadAsync(condition), what, cancellationToken);

    /// <inheritdoc cref="WaitOnTheTickAsync(Func{bool}, string, CancellationToken)"/>
    public Task WaitOnTheTickAsync(Func<bool> condition, string what, TimeSpan timeout, CancellationToken cancellationToken) =>
        WaitUntilAsync(() => ReadAsync(condition), what, timeout, cancellationToken);

    /// <summary>The copy a player is in and its run, read on the tick: <c>RunOf</c> walks the list of the running dungeons</summary>
    internal Task<(Map Copy, DungeonRun Run)> RunOfAsync(IPlayerEntity player) => ReadAsync(() =>
    {
        var copy = (Map)((PlayerEntity)player).SpawnedOn!;
        return (copy, Services.GetRequiredService<DungeonManager>().RunOf(copy)!);
    });

    /// <inheritdoc cref="OnTheTickAsync(Action)"/>
    public Task OnTheTickAsync(Func<Task> change) => Services.GetRequiredService<SimulationThread>().RunAsync(change);

    /// <summary>Puts an item in the player's inventory, like the GM command <c>/item</c> (ItemCommand), on the tick</summary>
    public async Task<ItemInstance> GiveItemAsync(IPlayerEntity player, uint itemId,
        Action<ItemInstance>? setup = null)
    {
        ArgumentNullException.ThrowIfNull(player);
        var instance = new ItemInstance { ItemId = itemId, Count = 1, PlayerId = player.Player.Id };
        setup?.Invoke(instance);
        await OnTheTickAsync(async () =>
        {
            using var move = MoveScope.Begin(MoveReason.GmCommand); // as if a GM gave it
            if (!await player.Inventory.PlaceItemAsync(instance))
            {
                throw new InvalidOperationException("No place in inventory");
            }

            using (var scope = Services.CreateScope())
            {
                await instance.PersistAsync(scope.ServiceProvider.GetRequiredService<IItemRepository>());
            }

            player.SendItem(instance);
        });
        return instance;
    }

    /// <summary>
    /// Spawns a monster like the GM command <c>/mob</c> (SpawnCommand), at an exact position. It joins the map
    /// on the next tick; nearby players then get its <see cref="SpawnCharacter"/>. Handed to the tick (S1-60), as
    /// the command does now: off it, the spawn fails the debug check.
    /// </summary>
    /// <summary>The seed has no NPC: a guard is a monster of the seed (<paramref name="monsterId"/>) that says it is an NPC, for this one entity only;
    /// <paramref name="asId"/> gives it the id of an NPC of the realm (a quest listens to that id)</summary>
    public MonsterEntity SpawnGuard(uint monsterId, int x, int y, uint? asId = null, IMap? on = null)
    {
        var real = Services.GetRequiredService<IMonsterManager>();
        var proto = new Pallasite.API.Core.Models.MonsterData();
        foreach (var property in typeof(Pallasite.API.Core.Models.MonsterData).GetProperties().Where(p => p is { CanRead: true, CanWrite: true }))
            property.SetValue(proto, property.GetValue(real.GetMonster(monsterId)));
        proto.Type = Pallasite.API.Game.Types.Entities.EEntityType.NPC;
        proto.Id = asId ?? monsterId;
        return SpawnMonster(proto.Id, x, y, new GuardProto(real, proto), on);
    }

    private sealed class GuardProto(IMonsterManager real, Pallasite.API.Core.Models.MonsterData npc) : IMonsterManager
    {
        public Task LoadAsync(CancellationToken token = default) => real.LoadAsync(token);
        public Pallasite.API.Core.Models.MonsterData? GetMonster(uint id) => id == npc.Id ? npc : real.GetMonster(id);
        public System.Collections.Immutable.ImmutableArray<Pallasite.API.Core.Models.MonsterData> GetMonsters() => real.GetMonsters();
    }

    public MonsterEntity SpawnMonster(uint monsterId, int x, int y, IMonsterManager? monsters = null, IMap? on = null)
    {
        var map = on ?? World.GetMapAt((uint)x, (uint)y) ?? throw new InvalidOperationException("No map there");
        var monster = new MonsterEntity(monsters ?? Services.GetRequiredService<IMonsterManager>(),
            Services.GetRequiredService<IDropProvider>(), Services.GetRequiredService<IAnimationManager>(),
            Services, map, Services.GetRequiredService<ILogger<TestServer>>(), monsterId, x, y);
        _ = Services.GetRequiredService<SimulationThread>().RunAsync(() =>
        {
            World.SpawnEntity(monster);
            return Task.CompletedTask;
        });
        return monster;
    }

    /// <summary>
    /// Waits for a server-side condition that no packet announces (a logout being saved, a tick being applied),
    /// checking it every 20 ms.
    /// </summary>
    public static Task WaitUntilAsync(Func<Task<bool>> condition, string what, CancellationToken cancellationToken) =>
        WaitUntilAsync(condition, what, ConditionTimeout, cancellationToken);

    /// <summary>The same, for a condition that takes longer by design (a countdown of the server's clock)</summary>
    public static async Task WaitUntilAsync(Func<Task<bool>> condition, string what, TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(condition);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cts.CancelAfter(timeout);
        try
        {
            while (!await condition())
            {
                await Task.Delay(20, cts.Token);
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException($"Not true within {timeout.TotalSeconds:0} s: {what}");
        }
    }

    /// <summary>Stops the host as a server shutdown does; its services stay readable until DisposeAsync</summary>
    public async Task StopHostAsync()
    {
        using var cts = new CancellationTokenSource(StopTimeout);
        _stopped = true;
        await _host!.StopAsync(cts.Token);
    }

    public async ValueTask DisposeAsync()
    {
        var simulation = _host?.Services.GetService<SimulationThread>();
        try
        {
            if (_host is not null)
            {
                using var cts = new CancellationTokenSource(StopTimeout);
                try
                {
                    if (!_stopped) await _host.StopAsync(cts.Token);
                }
                finally
                {
                    _host.Dispose();
                }
            }
        }
        finally
        {
            _logs.Dispose();

            // pooled SQLite connections keep database.db open on Windows
            SqliteConnection.ClearAllPools();
            try
            {
                Directory.Delete(_dataDir, true);
            }
            catch (IOException)
            {
                // best effort: a leftover temp folder is not worth failing the run
            }
        }

        // S1-60: a debug check that failed in a handler is only logged there (and not always); here it fails the test
        if (simulation is not null && simulation.FailedChecks.TryPeek(out var offTheTick))
        {
            throw new InvalidOperationException($"The world was read or changed off the tick: {offTheTick}");
        }

        if (SyncDatabaseCalls.TryPeek(out var held))
        {
            throw new InvalidOperationException($"{SyncDatabaseCalls.Count} synchronous database call(s) began on the tick, the first: {held}");
        }
    }

    /// <summary>
    /// Test accounts are hashed at BCrypt's lowest cost, which the login then verifies at too. At the server's cost a test
    /// process starts with its methods still unoptimised, and many logins at once took over 10 s each in BCrypt alone:
    /// "No Object on auth within 10 s".
    /// </summary>
    private sealed class TestPasswords : IPasswordHasher
    {
        public string HashPassword(AccountData account, string password) => BCrypt.Net.BCrypt.HashPassword(password, 4);

        public bool VerifyHash(string hash, string password) => BCrypt.Net.BCrypt.Verify(password, hash);
    }

    // ponytail: the port can be taken between releasing it here and the server binding it (InitializeAsync
    // retries); Port = 0 needs ServerBase to expose the bound endpoint.
    internal static (ushort Auth, ushort Game) GetFreePorts()
    {
        // one caller at a time, and no port twice in this process: servers that start together each released theirs before binding,
        // and the system could give the same one to the next caller
        lock (HandedPorts)
        {
            return (Free(), Free());
        }

        static ushort Free()
        {
            for (var tries = 0; ; tries++)
            {
                using var listener = new TcpListener(IPAddress.Loopback, 0);
                listener.Start();
                var port = (ushort)((IPEndPoint)listener.LocalEndpoint).Port;
                if (HandedPorts.Add(port) || tries >= 50) return port;
            }
        }
    }

    private static readonly HashSet<ushort> HandedPorts = [];

    /// <summary>A bind error, also inside the exception a host or a task wraps it in</summary>
    private static bool IsAddressInUse(Exception? e) => e switch
    {
        null => false,
        SocketException s => s.SocketErrorCode == SocketError.AddressAlreadyInUse,
        AggregateException a => a.InnerExceptions.Any(IsAddressInUse),
        _ => IsAddressInUse(e.InnerException)
    };

    /// <summary>The auth server, its ExecuteAsync (the bind) <paramref name="delay"/> late (<see cref="AuthBindDelay"/>)</summary>
    private sealed class LateAuthServer(
        TimeSpan delay,
        [FromKeyedServices(HostingOptions.MODE_AUTH)] IPacketManager packetManager,
        ILogger<AuthServer> logger,
        IServiceProvider serviceProvider,
        ServerClock clock,
        ICacheManager cacheManager) : AuthServer(packetManager, logger, serviceProvider, clock, cacheManager)
    {
        protected override async Task ExecuteAsync(CancellationToken token)
        {
            await Task.Delay(delay, token);
            await base.ExecuteAsync(token);
        }
    }

    private sealed class CapturingLoggerProvider : ILoggerProvider
    {
        private readonly ConcurrentQueue<string> _messages = new();
        public IReadOnlyCollection<string> Messages => _messages;

        public ILogger CreateLogger(string categoryName) => new CapturingLogger(this, categoryName);

        public void Dispose()
        {
        }

        private sealed class CapturingLogger(CapturingLoggerProvider provider, string category) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Information;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
                Func<TState, Exception?, string> formatter)
            {
                if (!IsEnabled(logLevel)) return;
                var message = formatter(state, exception);
                provider._messages.Enqueue($"{logLevel} {category}: {message}");
            }
        }
    }
}
