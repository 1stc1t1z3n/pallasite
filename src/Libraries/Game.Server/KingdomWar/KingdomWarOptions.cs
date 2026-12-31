namespace Pallasite.Game.KingdomWar;

/// <summary>The kingdom war (docs/design/combat/kingdom-war.md): <c>Game:KingdomWar</c>. The grounds are the operator's, in <c>kingdom-war.json</c></summary>
public class KingdomWarOptions
{
    /// <summary>False: the server has no kingdom war. To stay so until the load measurements of the design page are in</summary>
    public bool Enabled { get; set; }

    public int MinLevel { get; set; } = 50;

    public int MaxLevel { get; set; } = 99;

    /// <summary>The most characters of one kingdom in a war</summary>
    public int Places { get; set; } = 100;

    /// <summary>Who is away from the grounds this long loses his place to the next one</summary>
    public int AwayMinutes { get; set; } = 10;

    /// <summary>
    /// Our rule, off at 0: the longest one character has the key in his bag before it goes back to the boss's place, and then cannot take it for as long
    /// </summary>
    public int KeyHoldSeconds { get; set; }

    /// <summary>Of a hundred: the experience a monster of the war gives</summary>
    public int ExperiencePercent { get; set; } = 100;

    /// <summary>Whether the monsters of the war leave anything on the ground</summary>
    public bool MonsterDrops { get; set; } = true;

    /// <summary>From the key on the seal to the move to the Holy Land</summary>
    public int GateSeconds { get; set; } = 10;

    /// <summary>The points that end round one and round two</summary>
    public int RoundPoints { get; set; } = 250;

    /// <summary>What one monster counts in round two</summary>
    public int MonsterPoints { get; set; } = 1;

    public KingdomWarPoints Points { get; set; } = new();

    /// <summary>How long before the same killer and victim count again</summary>
    public int SameVictimSeconds { get; set; } = 300;

    public int AccessMinutes { get; set; } = 15;

    public int RoundOneMinutes { get; set; } = 20;

    public int RoundTwoMinutes { get; set; } = 20;

    public int BossMinutes { get; set; } = 10;

    /// <summary>After the last boss falls, before everybody goes home: time to pick up what it left</summary>
    public int AfterBossSeconds { get; set; } = 60;

    /// <summary>The falls on the Holy Land that put a character out</summary>
    public int Falls { get; set; } = 3;

    /// <summary>The protection after standing up</summary>
    public int ProtectSeconds { get; set; } = 5;

    /// <summary>He stands up with full HP and SP</summary>
    public bool StandUpFull { get; set; } = true;

    /// <summary>The winners' bonus, in percent of experience</summary>
    public int ExpBonus { get; set; } = 50;

    /// <summary>The winners' bonus, in percent of drop</summary>
    public int DropBonus { get; set; } = 20;

    public int BonusHours { get; set; } = 12;

    internal bool IsValid => !Enabled ||
        (MinLevel is >= 1 and <= 255 && MaxLevel >= MinLevel && MaxLevel <= 255 && Places is >= 1 and <= 300 && AwayMinutes is >= 1 and <= 120 && GateSeconds is >= 0 and <= 600 &&
         (KeyHoldSeconds == 0 || KeyHoldSeconds is >= 30 and <= 3600) && ExperiencePercent is >= 0 and <= 100 &&
         RoundPoints is >= 1 and <= 10_000 && MonsterPoints is >= 0 and <= 1000 && Points is { IsValid: true } && SameVictimSeconds is >= 1 and <= 3600 &&
         AccessMinutes is >= 1 and <= 240 && RoundOneMinutes is >= 1 and <= 240 && RoundTwoMinutes is >= 1 and <= 240 && BossMinutes is >= 1 and <= 240 &&
         AfterBossSeconds is >= 0 and <= 600 && Falls is >= 1 and <= 20 && ProtectSeconds is >= 0 and <= 60 && ExpBonus is >= 0 and <= 200 && DropBonus is >= 0 and <= 200 &&
         BonusHours is >= 1 and <= 168);

    internal const string Error = "Game:KingdomWar: with Enabled, MinLevel and MaxLevel go from 1 to 255 and MinLevel is not above MaxLevel; Places 1 to 300; AwayMinutes 1 to 120; " +
        "GateSeconds 0 to 600; KeyHoldSeconds 0 (no limit) or 30 to 3600; ExperiencePercent 0 to 100; RoundPoints 1 to 10000; MonsterPoints and Points 0 to 1000; SameVictimSeconds 1 to 3600; AccessMinutes, RoundOneMinutes, " +
        "RoundTwoMinutes and BossMinutes 1 to 240; Falls 1 to 20; AfterBossSeconds 0 to 600; ProtectSeconds 0 to 60; ExpBonus and DropBonus 0 to 200; BonusHours 1 to 168";
}

/// <summary>What a victim counts, by his level: from 30, from 40, and from 50 up</summary>
public class KingdomWarPoints
{
    public int From30 { get; set; } = 1;

    public int From40 { get; set; } = 2;

    public int From50 { get; set; } = 3;

    internal bool IsValid => From30 is >= 0 and <= 1000 && From40 is >= 0 and <= 1000 && From50 is >= 0 and <= 1000;
}
