namespace Pallasite.Game.Marriages;

/// <summary>Marriage (docs/design/social/marriage.md): <c>Game:Marriage</c>. The numbers are the public pages' unless the design page says "our choice"</summary>
public class MarriageOptions
{
    /// <summary>The map of the wedding; each ceremony has its own copy of it. Empty: weddings are closed (engaging still works)</summary>
    public string WeddingMap { get; set; } = "";

    /// <summary>Where each of the two comes in on the wedding map, and where the Wedding Planner stands (meters from the corner of the map)</summary>
    public MapSpot WeddingEntryFirst { get; set; } = new();

    public MapSpot WeddingEntrySecond { get; set; } = new();

    public MapSpot PlannerSpot { get; set; } = new();

    /// <summary>The NPC of the Wedding Planner, put in each copy (needed with a wedding map)</summary>
    public uint PlannerNpc { get; set; }

    /// <summary>The client's file of the wedding march, a name with no spaces; empty (default): the Planner offers no music</summary>
    public string WeddingMusic { get; set; } = "";

    /// <summary>Our choice: the most guests in one hall (0: none); the public pages name no limit</summary>
    public int MaxGuests { get; set; } = 50;

    /// <summary>Below this level a guest only watches: no emotions and no gift</summary>
    public int GuestLevel { get; set; } = 10;

    /// <summary>What a guest who saw the vows gets when the wedding ends (0: nothing); by default the middle red potion</summary>
    public uint GuestGift { get; set; } = 27002;

    /// <summary>How many of <see cref="GuestGift"/></summary>
    public int GuestGiftCount { get; set; } = 5;

    /// <summary>Our choice: a hall nobody is in for these seconds closes; the pair stays engaged</summary>
    public int EmptyHallSeconds { get; set; } = 120;

    /// <summary>Our choice: how long a pair that left its hall empty waits before it opens another</summary>
    public int EmptyHallPauseSeconds { get; set; } = 300;

    /// <summary>Our choice: the most ceremonies open at once on a process</summary>
    public int MaxWeddings { get; set; } = 5;

    /// <summary>False: the Old Lady and the guardian say that marriage is closed; nothing else changes</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>The least level of each of the two</summary>
    public int MinLevel { get; set; } = 25;

    /// <summary>The most levels between the two</summary>
    public int MaxLevelGap { get; set; } = 15;

    public bool RequireSameKingdom { get; set; } = true;

    /// <summary>Our choice: false, any two characters may marry. True asks one of each sex</summary>
    public bool RequireOppositeSex { get; set; }

    /// <summary>The yang the one who asks pays to be engaged</summary>
    public long EngageYang { get; set; } = 1_000_000;

    /// <summary>The yang each pays to divorce together</summary>
    public long DivorceTogetherYang { get; set; } = 500_000;

    /// <summary>The yang the one who asks pays to divorce alone</summary>
    public long DivorceAloneYang { get; set; } = 1_000_000;

    /// <summary>The hours after the engagement before a divorce is possible</summary>
    public int DivorceAfterHours { get; set; } = 24;

    /// <summary>How near the NPC (and the partner) each must stand, in meters</summary>
    public int RangeMeters { get; set; } = 10;

    /// <summary>The seconds the partner has to answer</summary>
    public int AnswerSeconds { get; set; } = 30;

    /// <summary>The seconds between two questions of the Old Lady to the same player (0: no pause)</summary>
    public int AskPauseSeconds { get; set; } = 10;

    /// <summary>The seconds an engaged pair has in the ceremony before the row is lost</summary>
    public int CeremonySeconds { get; set; } = 3600;

    /// <summary>Our choice: true, a lost ceremony gives the yang and the rings back</summary>
    public bool RefundOnLostCeremony { get; set; } = true;

    /// <summary>The item each gives at the Old Lady (0: engaging is closed)</summary>
    public uint EngagementRing { get; set; }

    /// <summary>The item each gets in return; used from the bag to go to the partner (0: engaging is closed)</summary>
    public uint WeddingRing { get; set; }

    /// <summary>The amulet of the lovers' items: putting it on is shown (0: none)</summary>
    public uint LoversAmulet { get; set; } = 71145;

    /// <summary>The Old Lady's NPCs (none: nobody to engage at)</summary>
    public IReadOnlyList<uint> OldLadyNpcs { get; set; } = [];

    /// <summary>The village guardians' NPCs where a pair divorces and a leftover Wedding Ring is handed in (none: nobody to divorce at)</summary>
    public IReadOnlyList<uint> GuardianNpcs { get; set; } = [];

    /// <summary>The percentage of his maximum MP the Wedding Ring costs (taken only when the use is allowed)</summary>
    public int RingMpPercent { get; set; } = 30;

    /// <summary>Maps where the Wedding Ring cannot be used, nor used to arrive (a copy refuses by being a copy). None: the realm lists them</summary>
    public IReadOnlyList<string> RingRefusedMaps { get; set; } = [];

    /// <summary>Maps that need a level to arrive at with the Wedding Ring (map name: level)</summary>
    public Dictionary<string, byte> RingLevelMaps { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The outfits: each of the two wears one of them. Empty: no outfit is asked</summary>
    public IReadOnlyList<uint> Outfits { get; set; } = [];

    /// <summary>Love points a day since the engagement (twice with the Feather of Lovers)</summary>
    public int LovePointsPerDay { get; set; } = 1;

    /// <summary>
    /// Our number: one love point from fighting takes this much experience times the square of the level of the one who gained it (with the Feather of
    /// Lovers, half of it)
    /// </summary>
    public int LoveExperienceFactor { get; set; } = 1500;

    /// <summary>The most the days, and the most the fighting, each add to the love points</summary>
    public int LoveCap { get; set; } = 30;

    /// <summary>The same two limits while the Feather of Lovers counts</summary>
    public int LoveFeatherCap { get; set; } = 40;

    /// <summary>The most love points fighting adds on one day, UTC. 0 (default): no limit, as no public page names one; the caps bound the total</summary>
    public int LoveFightPointsPerDay { get; set; }

    /// <summary>
    /// Our choice, off by default: the partner's items and the fighting points also need the two within the distance at which a party shares experience.
    /// Off: the same map is enough, as the public pages say
    /// </summary>
    public bool LoveSideBySide { get; set; }

    /// <summary>Our choice, off by default (0): fighting points also need the partner to have dealt or taken a monster's hit in these last seconds</summary>
    public int LovePartnerActiveSeconds { get; set; }

    /// <summary>What the lovers' items give at each step of the love points</summary>
    public LoverTiers Tiers { get; set; } = new();

    internal const string Error = "Game:Marriage: LovePointsPerDay and LoveFightPointsPerDay go from 0 to 50, LovePartnerActiveSeconds from 0 to 3600, LoveCap and LoveFeatherCap from 0 to 40, each list of Tiers is empty or four numbers from 0 to 1000 (Guard to 99), MinLevel goes from 1 to 250, the yang from 0 to the most a character holds, LoveExperienceFactor from 1 to 1000000000, DivorceAfterHours from 0, RangeMeters from 1, RingMpPercent from 0 to 100, AnswerSeconds from 5 to 600, AskPauseSeconds from 0 to 600, CeremonySeconds from 60 to 86400 MaxWeddings from 1 to 100, EmptyHallSeconds from 10 to 86400 EmptyHallPauseSeconds from 0 to 86400, MaxGuests from 0 to 200, GuestLevel from 0 to 250 and GuestGiftCount from 0 to 200; WeddingMusic has at most 64 letters, digits, _ - or . ; with a WeddingMap, PlannerNpc is set and the three points are not negative";

    internal bool IsValid => MinLevel is >= 1 and <= 250 && MaxLevelGap >= 0 && EngageYang is >= 0 and <= uint.MaxValue && DivorceTogetherYang is >= 0 and <= uint.MaxValue && DivorceAloneYang is >= 0 and <= uint.MaxValue &&
                             DivorceAfterHours >= 0 && RangeMeters >= 1 && RingMpPercent is >= 0 and <= 100 && AnswerSeconds is >= 5 and <= 600 && AskPauseSeconds is >= 0 and <= 600 && CeremonySeconds is >= 60 and <= 86400 &&
                             LovePointsPerDay is >= 0 and <= 50 && LoveExperienceFactor is >= 1 and <= 1_000_000_000 && LoveFightPointsPerDay is >= 0 and <= 50 && LovePartnerActiveSeconds is >= 0 and <= 3600 && MaxWeddings is >= 1 and <= 100 && EmptyHallSeconds is >= 10 and <= 86400 && EmptyHallPauseSeconds is >= 0 and <= 86400 && MaxGuests is >= 0 and <= 200 && WeddingMusic is { Length: <= 64 } && WeddingMusic.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-' or '.') && GuestLevel is >= 0 and <= 250 && GuestGiftCount is >= 0 and <= 200 &&
                             (string.IsNullOrEmpty(WeddingMap) || (PlannerNpc != 0 && WeddingEntryFirst.IsValid && WeddingEntrySecond.IsValid && PlannerSpot.IsValid)) && LoveCap is >= 0 and <= 40 && LoveFeatherCap is >= 0 and <= 40 &&
                             Tiers is { IsValid: true };

    /// <summary>The rings are set, so a pair can be engaged and divorced</summary>
    internal bool IsOpen => Enabled && EngagementRing != 0 && WeddingRing != 0;
}

/// <summary>A point of a map, in meters from its corner</summary>
public class MapSpot
{
    public int X { get; set; }

    public int Y { get; set; }

    internal bool IsValid => X >= 0 && Y >= 0;
}
