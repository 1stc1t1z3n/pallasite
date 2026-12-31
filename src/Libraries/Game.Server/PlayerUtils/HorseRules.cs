using Pallasite.API.Core.Models;
using Pallasite.Game.Extensions;

namespace Pallasite.Game;

/// <summary>
/// The state of a horse (docs/design/characters/horse.md, numbers of horse-numbers.md): pure functions. Nothing is counted down on the tick, the bars are
/// worked out from a time when they are read. Health is in points, stamina in thousandths of a full bar (0 to <see cref="Full"/>)
/// </summary>
public static class HorseRules
{
    public const int Full = 3000;
    public const byte MaxLevel = 30;

    /// <summary>0 beginner (1 to 10), 1 war (11 to 20), 2 military (21 to 30): for the number others see on a rider; <c>horse_state</c> carries the horse's level, not this</summary>
    public static int Kind(byte level) => (level - 1) / 10;

    /// <summary>
    /// The horse's values by its level: STR, DEX, VIT, INT and armour. The four stats are the public wiki's "Horse stats" table, the same as
    /// the original game (level 30 is the classic row, not the wiki's later one; the wiki has level 16 with the STR of 15, and level 23 with the DEX of
    /// 22, and so they stand here). Each counts for the rider only where it is above his own points. The armour: no public source: known at
    /// levels 1, 10, 11, 20, 21 and 30, a straight line between them (marked below); it counts where it is above what he wears on body, head, feet
    /// and shield together (docs/design/characters/horse-numbers.md)
    /// </summary>
    private static readonly (int Str, int Dex, int Vit, int Int, int Armour)[] Table =
    [
        (26, 35, 18, 9, 32), // 1
        (27, 36, 18, 9, 32), // 2 (armour in a straight line)
        (28, 38, 19, 9, 33), // 3 (armour in a straight line)
        (29, 39, 19, 10, 33), // 4 (armour in a straight line)
        (30, 40, 20, 10, 34), // 5 (armour in a straight line)
        (31, 41, 21, 10, 34), // 6 (armour in a straight line)
        (32, 42, 21, 11, 35), // 7 (armour in a straight line)
        (33, 44, 22, 11, 35), // 8 (armour in a straight line)
        (34, 45, 22, 11, 36), // 9 (armour in a straight line)
        (35, 46, 23, 12, 37), // 10
        (40, 53, 27, 13, 41), // 11
        (41, 54, 27, 14, 41), // 12 (armour in a straight line)
        (42, 56, 28, 14, 42), // 13 (armour in a straight line)
        (43, 57, 28, 14, 42), // 14 (armour in a straight line)
        (44, 58, 29, 15, 43), // 15 (armour in a straight line)
        (44, 59, 30, 15, 43), // 16 (armour in a straight line)
        (45, 60, 30, 15, 44), // 17 (armour in a straight line)
        (46, 62, 31, 15, 44), // 18 (armour in a straight line)
        (47, 63, 31, 16, 45), // 19 (armour in a straight line)
        (48, 64, 32, 16, 46), // 20
        (53, 71, 36, 18, 50), // 21
        (55, 74, 37, 18, 51), // 22 (armour in a straight line)
        (57, 74, 38, 19, 52), // 23 (armour in a straight line)
        (59, 78, 39, 20, 53), // 24 (armour in a straight line)
        (60, 80, 40, 20, 54), // 25 (armour in a straight line)
        (61, 81, 40, 20, 55), // 26 (armour in a straight line)
        (62, 83, 42, 21, 56), // 27 (armour in a straight line)
        (63, 84, 42, 21, 57), // 28 (armour in a straight line)
        (65, 87, 43, 22, 58), // 29 (armour in a straight line)
        (67, 89, 45, 22, 59), // 30
    ];

    public static (int Str, int Dex, int Vit, int Int) Stats(byte level)
    {
        var row = Table[Math.Clamp(level, (byte)1, MaxLevel) - 1];
        return (row.Str, row.Dex, row.Vit, row.Int);
    }

    /// <summary>The armour of the horse at this level, as the rider's body, head, feet and shield together must reach at least (+20 for a named horse, added by the caller)</summary>
    public static int Armour(byte level) => Table[Math.Clamp(level, (byte)1, MaxLevel) - 1].Armour;

    /// <summary>What a named horse adds to the rider's armour, over the "at least"</summary>
    public const int NamedArmour = 20;

    /// <summary>The seals that call a horse (Horse Picture, Armed Horse Book, Military Horse Book): used, not used up</summary>
    public static bool IsSeal(uint vnum) => vnum is >= 50051 and <= 50053;

    /// <summary>Hay, carrot, red ginseng (50054 to 50056): one for each kind of horse</summary>
    public static bool IsFood(uint vnum) => vnum is >= 50054 and <= 50056;

    /// <summary>The herbs that revive a dead horse (50057 to 50059): one for each kind, from the Stable Boy's side of the game</summary>
    public static bool IsHerb(uint vnum) => vnum is >= 50057 and <= 50059;

    /// <summary>The food that suits a horse of this level</summary>
    public static uint FoodOf(byte level) => (uint)(50054 + Kind(level));

    /// <summary>The seal (the picture of the horse) of a horse of this level: 50051, 50052, 50053</summary>
    public static uint SealOf(byte level) => (uint)(50051 + Kind(level));

    /// <summary>The herb that revives a horse of this level</summary>
    public static uint HerbOf(byte level) => (uint)(50057 + Kind(level));

    /// <summary>
    /// One food gives back one point and starts the hours again (outside, from now). False when it is dead (a herb does that) or full
    /// </summary>
    public static bool Feed(PlayerData p, DateTime now, HorseOptions o)
    {
        ArgumentNullException.ThrowIfNull(p);
        var health = Health(p, now, o);
        if (health == 0 || health >= MaxHealth(p.HorseLevel)) return false;
        p.HorseHealth = health + 1;
        p.HorseOutMs = 0;
        if (p.HorseOutSince is not null) p.HorseOutSince = now;
        return true;
    }

    /// <summary>A herb: both bars full, at home. The caller checked that it is dead</summary>
    public static void Revive(PlayerData p)
    {
        ArgumentNullException.ThrowIfNull(p);
        (p.HorseHealth, p.HorseStamina) = (MaxHealth(p.HorseLevel), Full);
        (p.HorseOutSince, p.HorseStaminaAt, p.HorseOutMs) = (null, null, 0);
    }

    /// <summary>SP a call costs, by the kind of the horse: 100, 200 or 300</summary>
    public static int CallCost(byte level) => 100 * (Kind(level) + 1);

    /// <summary>Chance in percent that the horse comes: 10 without the skill Horse Summon (131), 15 to 100 at its levels 1 to 10</summary>
    public static int CallChance(int skillLevel) => skillLevel <= 0 ? 10 : 15 + (Math.Min(skillLevel, 10) - 1) * 85 / 9;

    /// <summary>The number others see on a rider: 20101 to 20109, by kind and coat (0 no guild, 1 member, 2 leader)</summary>
    public static uint MountVnum(byte level, int coat) => (uint)(20101 + Kind(level) * 3 + coat);

    /// <summary>Points of health of a full horse: 4 at level 1, 33 at level 30</summary>
    public static int MaxHealth(byte level) => 3 + level;

    /// <summary>Seconds of riding from a full bar to none</summary>
    public static int RideSeconds(byte level, HorseOptions o)
    {
        ArgumentNullException.ThrowIfNull(o);
        var (first, minutes, step) = Kind(level) switch
        {
            0 => (1, o.BeginnerMinutes, o.BeginnerStep),
            1 => (11, o.WarMinutes, o.WarStep),
            _ => (21, o.MilitaryMinutes, o.MilitaryStep),
        };
        return (minutes + step * (level - first)) * 60;
    }

    /// <summary>Points of health now: the points kept less one for every <see cref="HorseOptions.HealthHours"/> outside</summary>
    public static int Health(PlayerData p, DateTime now, HorseOptions o)
    {
        ArgumentNullException.ThrowIfNull(p);
        ArgumentNullException.ThrowIfNull(o);
        return Math.Clamp(p.HorseHealth - (int)(OutsideMs(p, now) / PeriodMs(o)), 0, MaxHealth(p.HorseLevel));
    }

    /// <summary>Riding takes it down, standing gives it back (at half the pace by default); the time counts from <see cref="PlayerData.HorseStaminaAt"/></summary>
    public static int Stamina(PlayerData p, DateTime now, bool riding, HorseOptions o)
    {
        ArgumentNullException.ThrowIfNull(p);
        ArgumentNullException.ThrowIfNull(o);
        if (p.HorseStaminaAt is not { } since) return Math.Clamp(p.HorseStamina, 0, Full);
        var seconds = Math.Max(0, (now - since).TotalSeconds);
        var perSecond = (double)Full / RideSeconds(p.HorseLevel, o);
        var change = riding ? -seconds * perSecond : seconds * perSecond * o.RestPercent / 100;
        return (int)Math.Clamp(p.HorseStamina + change, 0, Full);
    }

    /// <summary>He gets on: the horse is outside and the stamina starts to go down</summary>
    public static void Mount(PlayerData p, DateTime now, HorseOptions o)
    {
        ArgumentNullException.ThrowIfNull(p);
        p.HorseStamina = Stamina(p, now, riding: false, o);
        p.HorseStaminaAt = now;
        p.HorseOutSince ??= now;
    }

    /// <summary>He gets off, the map changes or the player leaves: what the bars are now is kept, the horse goes home and no time counts there</summary>
    public static void Dismount(PlayerData p, DateTime now, HorseOptions o, bool riding = true)
    {
        ArgumentNullException.ThrowIfNull(p);
        p.HorseStamina = Stamina(p, now, riding, o);
        p.HorseStaminaAt = now; // resting from here
        var outside = OutsideMs(p, now);
        p.HorseHealth = Health(p, now, o);
        p.HorseOutMs = p.HorseHealth == 0 ? 0 : (int)(outside % PeriodMs(o)); // milliseconds: no fraction is lost at each getting off
        p.HorseOutSince = null;
    }

    /// <summary>
    /// What a save of a mounted player writes: the bars as they are now and the clock started again from now, so a crash is counted
    /// only up to this save (<see cref="AtLogin"/>)
    /// </summary>
    public static void Checkpoint(PlayerData p, DateTime now, HorseOptions o, bool riding = true)
    {
        ArgumentNullException.ThrowIfNull(p);
        if (p.HorseOutSince is null) return;
        Dismount(p, now, o, riding);
        p.HorseOutSince = now;
        p.HorseStaminaAt = now;
    }

    /// <summary>A row that was left out (a crash, a save while he rode): the horse is at home, and counted to the time of the last save and not a moment more</summary>
    public static void AtLogin(PlayerData p, HorseOptions o)
    {
        ArgumentNullException.ThrowIfNull(p);
        if (p.HorseOutSince is { } at) Dismount(p, at, o);
    }

    /// <summary>Milliseconds from now until the health is 0 while the horse stays outside</summary>
    public static long LifeMs(PlayerData p, DateTime now, HorseOptions o)
    {
        ArgumentNullException.ThrowIfNull(p);
        return Math.Max(0, Health(p, now, o) * PeriodMs(o) - OutsideMs(p, now) % PeriodMs(o));
    }

    /// <summary>The bar the client shows, 0 to 3: health 0 is dead, 1 up to 30 %, 2 up to 70 %, 3 above</summary>
    public static int HealthBar(int points, byte level) => points <= 0 ? 0 : Bar(points * 100.0 / MaxHealth(level));

    /// <summary>Stamina: 0 up to 10 %, then 1 up to 30 %, 2 up to 70 %, 3 above</summary>
    public static int StaminaBar(int milli) => milli * 100.0 / Full <= 10 ? 0 : Bar(milli * 100.0 / Full);

    private static int Bar(double percent) => percent <= 30 ? 1 : percent <= 70 ? 2 : 3;

    private static long PeriodMs(HorseOptions o) => o.HealthHours * 3_600_000L;

    private static long OutsideMs(PlayerData p, DateTime now) =>
        p.HorseOutMs + (p.HorseOutSince is { } since ? (long)Math.Max(0, (now - since).TotalMilliseconds) : 0);
}
