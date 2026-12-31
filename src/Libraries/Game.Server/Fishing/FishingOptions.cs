namespace Pallasite.Game.Fishing;

/// <summary>Fishing (docs/design/items/fishing.md): <c>Game:Fishing</c>. The fish, the rods and the baits are in the operator's file <c>fishing.json</c>; with no file nothing can be caught</summary>
public class FishingOptions
{
    /// <summary>False: the cast is read and answered with a line, nothing else</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>The level from which one fishes (30 on the public page)</summary>
    public int MinLevel { get; set; } = 30;

    /// <summary>The seconds from the cast to the bite are drawn between these (10 to 40 on the public page)</summary>
    public int BiteMinSeconds { get; set; } = 10;

    /// <summary>See <see cref="BiteMinSeconds"/></summary>
    public int BiteMaxSeconds { get; set; } = 40;

    /// <summary>The seconds after the bite in which the pull counts; later is a failure (6 on the public page)</summary>
    public double PullWindowSeconds { get; set; } = 6;

    /// <summary>
    /// How far from the best moment on the public page of a fish the draw may move it, in steps of 0.2 s, up and down. A person who sees the float move
    /// and pulls when it feels right is inside it; a program that pulls at the same instant every time is not always at the best one.
    /// 0 moves nothing.
    /// </summary>
    public int BestMomentJitterSteps { get; set; } = 2;

    /// <summary>The farthest the water may be in front of the player, in meters; the client casts 6 m</summary>
    public int ReachMeters { get; set; } = 8;

    /// <summary>The nearest, in meters</summary>
    public int NearMeters { get; set; } = 2;

    /// <summary>The least seconds between two casts of the same player</summary>
    public double MinSecondsBetweenCasts { get; set; } = 2;

    /// <summary>The most casts of one player in <see cref="CastsWindowMinutes"/>; 0 is no limit</summary>
    public int MaxCastsPerWindow { get; set; } = 120;

    /// <summary>The minutes of the window of <see cref="MaxCastsPerWindow"/></summary>
    public int CastsWindowMinutes { get; set; } = 60;

    /// <summary>The monster number of the campfire (an NPC of the client's data); 0: no campfire is available</summary>
    public uint CampfireVnum { get; set; }

    /// <summary>How long a campfire burns, in seconds</summary>
    public int CampfireSeconds { get; set; } = 40;

    /// <summary>The seed of the draw; 0 is a different one at each start. A test sets it, and the draws of a cast follow from it</summary>
    public int Seed { get; set; }

    internal bool IsValid => CampfireSeconds is >= 1 and <= 3600 && MinLevel is >= 1 and <= 250 && BiteMinSeconds >= 1 && BiteMaxSeconds >= BiteMinSeconds && PullWindowSeconds is > 0 and <= 60 &&
                             BestMomentJitterSteps is >= 0 and <= 10 && NearMeters >= 0 && ReachMeters > NearMeters && ReachMeters <= 30 &&
                             MinSecondsBetweenCasts >= 0 && MaxCastsPerWindow >= 0 && CastsWindowMinutes >= 1;
}
