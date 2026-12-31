namespace Pallasite.Game.Marriages;

/// <summary>What the lovers' items give one player now (docs/design/social/marriage.md): all of it only against monsters</summary>
/// <param name="Pierce">Points of chance of a piercing hit</param>
/// <param name="Critical">Points of chance of a critical hit</param>
/// <param name="Experience">Percent more experience from kills</param>
/// <param name="Guard">Percent less damage taken from monsters</param>
/// <param name="Attack">Attack added to a hit</param>
/// <param name="Defence">Defence added against a hit</param>
internal readonly record struct LoverBonus(int Pierce, int Critical, int Experience, int Guard, int Attack, int Defence);

/// <summary>
/// The lovers' items' numbers at the four steps of the love points (50 to 64, 65 to 79, 80 to 99, 100): <c>Game:Marriage:Tiers</c>. An empty list keeps
/// the default. The numbers at 100 are those of the public item pages; the steps below are our choice
/// </summary>
public class LoverTiers
{
    private static readonly int[] DefaultPierce = [4, 5, 6, 8], DefaultCritical = [4, 5, 6, 8], DefaultExperience = [10, 12, 15, 20],
        DefaultGuard = [7, 9, 11, 15], DefaultAttack = [20, 25, 30, 40], DefaultDefence = [12, 16, 20, 30];

    public IReadOnlyList<int> Pierce { get; set; } = [];
    public IReadOnlyList<int> Critical { get; set; } = [];
    public IReadOnlyList<int> Experience { get; set; } = [];
    public IReadOnlyList<int> Guard { get; set; } = [];
    public IReadOnlyList<int> Attack { get; set; } = [];
    public IReadOnlyList<int> Defence { get; set; } = [];

    internal bool IsValid => Ok(Pierce, 1000) && Ok(Critical, 1000) && Ok(Experience, 1000) && Ok(Guard, 99) && Ok(Attack, 1000) && Ok(Defence, 1000);

    private static bool Ok(IReadOnlyList<int>? list, int most) => list is { Count: 0 or 4 } && list.All(x => x >= 0 && x <= most);

    internal LoverBonus At(LoverItems worn, int step)
    {
        int Of(LoverItems item, IReadOnlyList<int> set, int[] fallback) => (worn & item) == 0 ? 0 : set.Count == 4 ? set[step] : fallback[step];
        return new(Of(LoverItems.Pierce, Pierce, DefaultPierce), Of(LoverItems.Critical, Critical, DefaultCritical),
            Of(LoverItems.Experience, Experience, DefaultExperience), Of(LoverItems.Guard, Guard, DefaultGuard),
            Of(LoverItems.Attack, Attack, DefaultAttack), Of(LoverItems.Defence, Defence, DefaultDefence));
    }
}
