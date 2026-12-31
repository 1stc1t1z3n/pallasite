namespace Pallasite.Game;

/// <summary>
/// What a special item (the two special places) does besides its own applies: the closed list an entry of <c>Game:Special:Kinds</c> picks from by name
/// (docs/design/items/special-slots.md)
/// </summary>
internal enum SpecialItemEffect
{
    None = 0,

    /// <summary>More experience from kills, by Percent; the bonuses of two worn items and of the shop are each on the result of the last</summary>
    Experience,

    /// <summary>The chance of the items a kill drops is doubled (once, whatever else gives it: a bought status, other gloves)</summary>
    DropChance,

    /// <summary>The chance that a kill drops yang is doubled, up to 100 % (the chance, not the amount)</summary>
    YangChance,

    /// <summary>The yang of a kill goes straight to the purse of whoever owns the kill</summary>
    ThirdHand,

    /// <summary>The negative rank recovers 12 points a minute instead of 6</summary>
    RankByTime,

    /// <summary>The negative rank gains 1.4 a kill instead of 0.7</summary>
    RankByKill,

    /// <summary>Worn by the party leader: Percent more points of party experience (the original's book gives 30)</summary>
    LeaderBook,

    /// <summary>Movement speed, Percent points more (the original's wind shoes give 30)</summary>
    MoveSpeed,

    /// <summary>The Fishing Book: the fish at a bite is told, and a place's list with the Book is used (docs/design/items/fishing.md)</summary>
    FishingBook,

    /// <summary>The Feather of Lovers: a married or engaged pair's love points grow faster (docs/design/social/marriage.md)</summary>
    LoveFeather,

    /// <summary>The Earrings of Harmony: piercing hit chance, for a married pair, against monsters; the number is <c>Game:Marriage:Tiers</c>, as for the five below</summary>
    LoversPierce,

    /// <summary>The Earrings of Love: critical hit chance</summary>
    LoversCritical,

    /// <summary>The Love Bracelet: more experience</summary>
    LoversExperience,

    /// <summary>The Harmony Bracelet: less damage taken from monsters</summary>
    LoversGuard,

    /// <summary>The Necklace of Love: attack</summary>
    LoversAttack,

    /// <summary>The Necklace of Harmony: defence</summary>
    LoversDefence,

    /// <summary>The Emotion Mask: with a kind of this effect in the list, the emotions ask for it (docs/design/social/emotions.md)</summary>
    EmotionMask,

    /// <summary>The Language Ring: whoever wears it reads every kingdom's language, and every kingdom reads him (docs/design/social/kingdom-languages.md)</summary>
    LanguageRing,

    /// <summary>The Fugitive's Cape: the rank shows as neutral, and it is the shown rank that says who may hit whom and what a killer loses</summary>
    HideRank,

    /// <summary>The running stamina falls Percent less (docs/design/characters/running-stamina.md)</summary>
    StaminaSaver,
}

/// <summary>Which of the lovers' items are worn</summary>
[Flags]
internal enum LoverItems
{
    None = 0,
    Pierce = 1,
    Critical = 2,
    Experience = 4,
    Guard = 8,
    Attack = 16,
    Defence = 32,
}

/// <summary>What the two worn special items give, worked out when the equipment changes: one place to ask, nothing counted on a kill or a hit</summary>
internal readonly record struct SpecialGains
{
    /// <summary>The experience factor over 10000 (one bonus of 50 and one of 20 make 150 * 120 = 18000, that is x1.8)</summary>
    public int ExperienceOver10000 { get; init; }

    public bool DropChance { get; init; }

    public bool YangChance { get; init; }

    public bool ThirdHand { get; init; }

    public bool RankByTime { get; init; }

    public bool RankByKill { get; init; }

    public int LeaderBook { get; init; }

    public int MoveSpeed { get; init; }

    public bool FishingBook { get; init; }

    public bool LoveFeather { get; init; }

    public LoverItems LoverItems { get; init; }
    public bool EmotionMask { get; init; }
    public bool LanguageRing { get; init; }
    public bool HideRank { get; init; }
    public int StaminaSaved { get; init; }

    /// <summary>The experience after the bonuses: each on the result of the last, as one factor (no worn item: unchanged)</summary>
    public long Experience(long exp) => ExperienceOver10000 is 0 or 10000 ? exp : exp * ExperienceOver10000 / 10000;

    /// <summary>Adds the effect of one worn item</summary>
    public SpecialGains With(SpecialItemEffect effect, int percent) => effect switch
    {
        SpecialItemEffect.Experience => this with { ExperienceOver10000 = (ExperienceOver10000 == 0 ? 100 : ExperienceOver10000 / 100) * (100 + percent) },
        SpecialItemEffect.DropChance => this with { DropChance = true },
        SpecialItemEffect.YangChance => this with { YangChance = true },
        SpecialItemEffect.ThirdHand => this with { ThirdHand = true },
        SpecialItemEffect.RankByTime => this with { RankByTime = true },
        SpecialItemEffect.RankByKill => this with { RankByKill = true },
        SpecialItemEffect.LeaderBook => this with { LeaderBook = LeaderBook + percent },
        SpecialItemEffect.MoveSpeed => this with { MoveSpeed = MoveSpeed + percent },
        SpecialItemEffect.FishingBook => this with { FishingBook = true },
        SpecialItemEffect.LoveFeather => this with { LoveFeather = true },
        SpecialItemEffect.LoversPierce => this with { LoverItems = LoverItems | LoverItems.Pierce },
        SpecialItemEffect.LoversCritical => this with { LoverItems = LoverItems | LoverItems.Critical },
        SpecialItemEffect.LoversExperience => this with { LoverItems = LoverItems | LoverItems.Experience },
        SpecialItemEffect.LoversGuard => this with { LoverItems = LoverItems | LoverItems.Guard },
        SpecialItemEffect.LoversAttack => this with { LoverItems = LoverItems | LoverItems.Attack },
        SpecialItemEffect.LoversDefence => this with { LoverItems = LoverItems | LoverItems.Defence },
        SpecialItemEffect.EmotionMask => this with { EmotionMask = true },
        SpecialItemEffect.LanguageRing => this with { LanguageRing = true },
        SpecialItemEffect.HideRank => this with { HideRank = true },
        SpecialItemEffect.StaminaSaver => this with { StaminaSaved = Math.Min(100, StaminaSaved + percent) },
        _ => this,
    };
}

/// <summary>A player who has the gains of the worn special items (the drops and the party ask this, not the whole player interface)</summary>
internal interface IHasSpecialGains
{
    SpecialGains SpecialGains { get; }
}
