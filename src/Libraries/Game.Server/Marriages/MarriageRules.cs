using Pallasite.Game.Persistence.Entities;

namespace Pallasite.Game.Marriages;

/// <summary>Why a step of marriage is refused; <see cref="None"/> is allowed</summary>
public enum MarriageRefusal
{
    None,
    Closed,
    SameCharacter,
    NotHere,
    Dead,
    Busy,
    TooFar,
    Level,
    LevelGap,
    Kingdom,
    Sex,
    AlreadyPaired,
    ChangingKingdom,
    NoRing,
    NoOutfit,
    NoYang,
    ServedAlready,
    NotPaired,
    TooSoon
}

/// <summary>A refusal and whose fault it is (so the text can be to the right one or to both)</summary>
public readonly record struct MarriageVerdict(MarriageRefusal Reason, bool ThePartner)
{
    public bool Allowed => Reason == MarriageRefusal.None;
    internal static MarriageVerdict Ok => default;
}

/// <summary>What the rules need to know of one character at the moment of the last answer. The caller fills it from the world, in the tick</summary>
public readonly record struct Spouse(uint Id, int Level, byte Kingdom, bool Female, bool Here, bool Alive, bool Busy, bool Near, bool InPair, bool ChangingKingdom,
    bool HasEngagementRing, bool HasWeddingRing, bool WearsOutfit, long Yang);

/// <summary>The rules of marriage, as pure functions of data (docs/design/social/marriage.md). Every step reads both characters again at its last answer</summary>
public static class MarriageRules
{
    /// <summary>Engage: both, then the asker's yang; the first refusal in the order of the page, the asker's before the partner's</summary>
    public static MarriageVerdict Engage(Spouse asker, Spouse partner, MarriageOptions options, bool npcServesAnother)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (!options.IsOpen) return new(MarriageRefusal.Closed, false);
        if (asker.Id == partner.Id) return new(MarriageRefusal.SameCharacter, false);
        if (npcServesAnother) return new(MarriageRefusal.ServedAlready, false);
        foreach (var (who, isPartner) in new[] { (asker, false), (partner, true) })
        {
            if (!who.Here) return new(MarriageRefusal.NotHere, isPartner);
            if (!who.Alive) return new(MarriageRefusal.Dead, isPartner);
            if (who.Busy) return new(MarriageRefusal.Busy, isPartner);
            if (!who.Near) return new(MarriageRefusal.TooFar, isPartner);
            if (who.Level < options.MinLevel) return new(MarriageRefusal.Level, isPartner);
            if (who.InPair) return new(MarriageRefusal.AlreadyPaired, isPartner);
            if (who.ChangingKingdom) return new(MarriageRefusal.ChangingKingdom, isPartner);
            if (!who.HasEngagementRing) return new(MarriageRefusal.NoRing, isPartner);
            if (options.Outfits.Count > 0 && !who.WearsOutfit) return new(MarriageRefusal.NoOutfit, isPartner);
        }

        if (Math.Abs(asker.Level - partner.Level) > options.MaxLevelGap) return new(MarriageRefusal.LevelGap, false);
        if (options.RequireSameKingdom && asker.Kingdom != partner.Kingdom) return new(MarriageRefusal.Kingdom, false);
        if (options.RequireOppositeSex && asker.Female == partner.Female) return new(MarriageRefusal.Sex, false);
        if (asker.Yang < options.EngageYang) return new(MarriageRefusal.NoYang, false);
        return MarriageVerdict.Ok;
    }

    /// <summary>The two engaged characters may be married by the Planner: both present, alive, near him, and still the pair of the row</summary>
    public static MarriageVerdict Marry(Marriage row, Spouse asker, Spouse partner)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (row.State != MarriageState.Engaged || row.PartnerOf(asker.Id) != partner.Id || row.PartnerOf(partner.Id) != asker.Id) return new(MarriageRefusal.NotPaired, false);
        foreach (var (who, isPartner) in new[] { (asker, false), (partner, true) })
        {
            if (!who.Here) return new(MarriageRefusal.NotHere, isPartner);
            if (!who.Alive) return new(MarriageRefusal.Dead, isPartner);
            if (who.Busy) return new(MarriageRefusal.Busy, isPartner);
            if (!who.Near) return new(MarriageRefusal.TooFar, isPartner);
        }

        return MarriageVerdict.Ok;
    }

    /// <summary>
    /// The hours that must pass before a divorce: from the wedding; for a pair that never married, from the engagement (our choice, so nobody is held by a
    /// wedding that cannot happen)
    /// </summary>
    public static bool DivorceAllowedAt(Marriage row, DateTime now, MarriageOptions options)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(options);
        return now - (row.MarriedAt ?? row.EngagedAt) >= TimeSpan.FromHours(options.DivorceAfterHours);
    }

    /// <summary>Divorce together: both present and near the guardian, each with the yang; the partner says yes (the caller asked already). No ring is asked: nobody is held for having lost his</summary>
    public static MarriageVerdict DivorceTogether(Marriage row, Spouse asker, Spouse partner, DateTime now, MarriageOptions options)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(options);
        if (!options.Enabled) return new(MarriageRefusal.Closed, false);
        if (row.PartnerOf(asker.Id) != partner.Id || row.PartnerOf(partner.Id) != asker.Id) return new(MarriageRefusal.NotPaired, false);
        if (!DivorceAllowedAt(row, now, options)) return new(MarriageRefusal.TooSoon, false);
        foreach (var (who, isPartner) in new[] { (asker, false), (partner, true) })
        {
            if (!who.Here) return new(MarriageRefusal.NotHere, isPartner);
            if (!who.Alive) return new(MarriageRefusal.Dead, isPartner);
            if (who.Busy) return new(MarriageRefusal.Busy, isPartner);
            if (!who.Near) return new(MarriageRefusal.TooFar, isPartner);
            if (who.Yang < options.DivorceTogetherYang) return new(MarriageRefusal.NoYang, isPartner);
        }

        return MarriageVerdict.Ok;
    }

    /// <summary>Divorce alone: only the asker is looked at; the partner may be anywhere</summary>
    public static MarriageVerdict DivorceAlone(Marriage row, Spouse asker, DateTime now, MarriageOptions options)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(options);
        if (!options.Enabled) return new(MarriageRefusal.Closed, false);
        if (row.LowPlayerId != asker.Id && row.HighPlayerId != asker.Id) return new(MarriageRefusal.NotPaired, false);
        if (!DivorceAllowedAt(row, now, options)) return new(MarriageRefusal.TooSoon, false);
        if (!asker.Here) return new(MarriageRefusal.NotHere, false);
        if (!asker.Alive) return new(MarriageRefusal.Dead, false);
        if (asker.Busy) return new(MarriageRefusal.Busy, false);
        if (!asker.Near) return new(MarriageRefusal.TooFar, false);
        if (asker.Yang < options.DivorceAloneYang) return new(MarriageRefusal.NoYang, false);
        return MarriageVerdict.Ok;
    }

    // ---- love points (M5 uses them; they are here with their tests because they are pure)

    /// <summary>The least and the most the number shows</summary>
    public const int MinPoints = 50, MaxPoints = 100;

    /// <summary>The units of fighting that make one point</summary>
    public const long UnitsPerPoint = 1_000_000;

    /// <summary>
    /// The love points now: 50 + days since the engagement (<see cref="MarriageOptions.LovePointsPerDay"/> a day, twice with the Feather of Lovers) + the fighting
    /// (one point for each <see cref="UnitsPerPoint"/>), each part up to the cap (<see cref="MarriageOptions.LoveCap"/>, <see cref="MarriageOptions.LoveFeatherCap"/>
    /// with the feather), never above 100. The days come from the server's clock; a clock that went back gives 0 days.
    /// </summary>
    public static int LovePoints(DateTime engagedAt, long fightUnits, DateTime now, bool feather, MarriageOptions? options = null)
    {
        options ??= Defaults;
        var days = Math.Max(0, (now - engagedAt).Days);
        var cap = feather ? options.LoveFeatherCap : options.LoveCap;
        var fromDays = (int)Math.Min(cap, (long)days * options.LovePointsPerDay * (feather ? 2 : 1));
        var fromFight = (int)Math.Min(cap, Math.Clamp(fightUnits, 0, Marriage.MaxFightUnits) / UnitsPerPoint);
        return Math.Min(MaxPoints, MinPoints + fromDays + fromFight);
    }

    private static readonly MarriageOptions Defaults = new();

    /// <summary>
    /// The units after one gain of experience while both are on the same map: <see cref="UnitsPerPoint"/> for each <paramref name="factor"/> x level squared
    /// of experience (twice with the feather), added to <paramref name="current"/> and cut to 0 to <see cref="Marriage.MaxFightUnits"/>. It is worked out in
    /// 128 bits, so one very large gain does not overflow.
    /// </summary>
    public static long AddFightUnits(long current, long experience, int level, bool feather, int factor = 1500)
    {
        var before = Math.Clamp(current, 0, Marriage.MaxFightUnits);
        if (experience <= 0 || level < 1 || factor < 1) return before;
        var gain = (Int128)experience * UnitsPerPoint * (feather ? 2 : 1) / ((Int128)factor * level * level);
        return (long)Int128.Min(Marriage.MaxFightUnits, before + gain);
    }

    /// <summary>
    /// <see cref="AddFightUnits"/> with the daily limit: no more than <paramref name="pointsPerDay"/> points are gained on one day (0: no limit). A new day
    /// starts the count again; a clock that went back does not
    /// </summary>
    public static (long Units, int Day, long DayUnits) Fight(long units, int day, long dayUnits, long experience, int level, bool feather, int today, int pointsPerDay, int factor = 1500)
    {
        if (today > day) (day, dayUnits) = (today, 0);
        var before = Math.Clamp(units, 0, Marriage.MaxFightUnits);
        var gain = AddFightUnits(before, experience, level, feather, factor) - before;
        if (pointsPerDay > 0) gain = Math.Min(gain, Math.Max(0, pointsPerDay * UnitsPerPoint - dayUnits));
        return (before + gain, day, dayUnits + gain);
    }

    /// <summary>The step of the items' tables: 0 for 50 to 64, 1 for 65 to 79, 2 for 80 to 99, 3 for 100</summary>
    public static int Step(int points) => points >= 100 ? 3 : points >= 80 ? 2 : points >= 65 ? 1 : 0;
}
