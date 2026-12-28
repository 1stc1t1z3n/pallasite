using Pallasite.Game.Content;

namespace Pallasite.Game.Dungeons;

/// <summary>
/// What the prize of a dungeon file may give (<c>Game:Dungeons:Limits</c>): whoever writes the files cannot make a gift of the economy. A missing option is
/// the safe default. A prize over a limit is the error <see cref="ContentCodes.OverLimit"/> and that dungeon stays off; to give more the realm raises the
/// option on purpose.
/// </summary>
public sealed class DungeonLimits
{
    /// <summary>Monsters at once in a step of a phase: <c>Game:Dungeons:MaxMonstersAtOnce</c>, put here by who reads the files (not a key of this section)</summary>
    internal int MaxMonsters { get; set; } = DungeonFile.MaxMonstersAtOnce;

    public const int DefaultMonstersOfCopies = 6000;

    /// <summary>Monsters of all the copies together: <c>Game:Dungeons:MaxMonstersOfCopies</c>, put here as <see cref="MaxMonsters"/></summary>
    internal int MaxOfCopies { get; set; } = DefaultMonstersOfCopies;

    /// <summary>Yang of the prize of one win</summary>
    public uint MaxYang { get; set; } = 100_000;

    /// <summary>Experience of the prize of one win</summary>
    public uint MaxExperience { get; set; } = 1_000_000;

    /// <summary>The count of one item of the prize</summary>
    public int MaxItemCount { get; set; } = 20;

    /// <summary>Items in the prize</summary>
    public int MaxItemsPerPrize { get; set; } = 10;

    /// <summary>Items a dungeon file can never give, on top of <see cref="NeverGiven"/> (what this option holds is added to it, never takes from it)</summary>
    public HashSet<uint> ItemsNeverGiven { get; set; } = [];

    /// <summary>The built-in minimum: the seals of the horses are made by the stable boy's quest only</summary>
    public static IReadOnlySet<uint> NeverGiven { get; } = new HashSet<uint> { 50051, 50052, 50053 };

    internal void Check(DungeonPrize prize, string file, ContentReport report)
    {
        void Over(string pointer, string what, long limit, long found) =>
            report.Error(file, pointer, ContentCodes.OverLimit, $"{what} is {found}, the limit is {limit} (Game:Dungeons:Limits)");
        if (prize.Yang > MaxYang) Over("/prize/yang", "the yang of the prize", MaxYang, prize.Yang);
        if (prize.Experience > MaxExperience) Over("/prize/experience", "the experience of the prize", MaxExperience, prize.Experience);
        if (prize.ItemList.Count > MaxItemsPerPrize) Over("/prize/items", "the items of the prize", MaxItemsPerPrize, prize.ItemList.Count);
        for (var i = 0; i < prize.ItemList.Count; i++)
        {
            var item = prize.ItemList[i];
            if (item.Count > MaxItemCount) Over($"/prize/items/{i}/count", "the count of an item", MaxItemCount, item.Count);
            if (ItemsNeverGiven.Contains(item.Item) || NeverGiven.Contains(item.Item)) report.Error(file, $"/prize/items/{i}/item", ContentCodes.OverLimit, $"the item {item.Item} is never given by a file (Game:Dungeons:Limits:ItemsNeverGiven)");
        }
    }
}
