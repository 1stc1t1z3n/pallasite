namespace E2E;

/// <summary>What the tests know of M1 (<c>sino_01</c>), which is a file (content/quests/sino_01.quest, a script) and has no class</summary>
internal static class Newcomer
{
    public const string Id = "sino_01";
    public const uint Captain = 20355, Guard = 20354, WildDog = 101, RedPotion = 27001;
    public const int Dogs = 10;

    /// <summary>A file of content/quests, read from the repository</summary>
    public static string Shipped(string name)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "content", "quests", name))) dir = dir.Parent;
        return File.ReadAllText(Path.Combine(dir?.FullName ?? throw new FileNotFoundException(name), "content", "quests", name));
    }
}
