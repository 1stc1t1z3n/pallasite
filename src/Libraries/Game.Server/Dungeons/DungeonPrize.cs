namespace Pallasite.Game.Dungeons;

/// <summary>
/// What a won dungeon gives each character that took part (docs/design/instances.md section 4): the experience every time, and for the first
/// <see cref="PerDay"/> wins of the day also the items and the yang
/// </summary>
internal sealed record DungeonPrize(int PerDay, uint Experience = 0, IReadOnlyList<PrizeItem>? Items = null, uint Yang = 0, int ExperienceOverLimitPercent = DungeonPrize.DefaultOverLimitPercent, string? CountsAs = null)
{
    /// <summary>The name the day's count of prizes is kept under: the files of one cave with a guard each (one per kingdom) name the same, and a prize won at one guard counts at the others. Without it, the id of the file</summary>
    public string CountKey(string fileId) => CountsAs ?? fileId;

    /// <summary>The share of the experience of a win after the limit of the day, when the file says none (25: a quarter of it)</summary>
    public const int DefaultOverLimitPercent = 25;

    public const int MaxPerDay = 10;
    public const int MaxItems = 10;

    public IReadOnlyList<PrizeItem> ItemList => Items ?? [];

    /// <summary>The experience of a win after the limit of the day: the share the file says, or <see cref="DefaultOverLimitPercent"/></summary>
    public uint OverLimitExperience => (uint)((ulong)Experience * (uint)ExperienceOverLimitPercent / 100);

    /// <summary>Why the prize is not good, or null</summary>
    public string? Why()
    {
        if (PerDay is < 1 or > MaxPerDay) return $"prize.perDay is 1 to {MaxPerDay}";
        if (CountsAs is not null && (string.IsNullOrWhiteSpace(CountsAs) || CountsAs.Length > 64)) return "prize.countsAs is a name of 1 to 64 characters: leave it out for the id of the file";
        if (ExperienceOverLimitPercent is < 0 or > 100) return "prize.experienceOverLimitPercent is 0 to 100";
        if (Experience == 0 && Yang == 0 && ItemList.Count == 0) return "prize gives nothing";
        if (ItemList.Count > MaxItems) return $"prize has at most {MaxItems} items";
        for (var i = 0; i < ItemList.Count; i++)
        {
            if (ItemList[i] is not { } item) return $"prize.items[{i}] is empty";
            if (item.Item == 0) return $"prize.items[{i}].item is the vnum of the item";
            if (item.Count is < 1 or > 200) return $"prize.items[{i}].count is 1 to 200";
            if (item.OneIn is < 1 or > 1_000_000) return $"prize.items[{i}].oneIn is 1 to 1000000";
        }

        return null;
    }

    /// <summary>
    /// The items of the draw <paramref name="seed"/>: each entry comes out when its own roll of the seed is 0 in <c>oneIn</c>. The same seed gives the
    /// same items, so a full bag that asks again gets what it was drawn the first time (and nobody keeps it full to draw until he likes it). The roll
    /// is written here and not taken from <see cref="Random"/>, whose sequence a new runtime may change under a seed that is already saved
    /// </summary>
    public IReadOnlyList<PrizeItem> Draw(int seed)
    {
        var drawn = new List<PrizeItem>();
        for (var i = 0; i < ItemList.Count; i++)
        {
            if (Roll(seed, i) % (ulong)ItemList[i].OneIn == 0) drawn.Add(ItemList[i]);
        }

        return drawn;
    }

    // SplitMix64 of the seed and the place of the entry
    private static ulong Roll(int seed, int index)
    {
        var z = unchecked((ulong)(uint)seed * 0x9E3779B97F4A7C15UL + (ulong)(index + 1) * 0xBF58476D1CE4E5B9UL);
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        return z ^ (z >> 31);
    }
}

/// <param name="Item">The vnum</param>
/// <param name="Count">How many of it</param>
/// <param name="OneIn">1 always, 6 one time in six</param>
internal sealed record PrizeItem(uint Item, int Count = 1, int OneIn = 1);
