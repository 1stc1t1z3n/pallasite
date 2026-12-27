namespace E2E;

/// <summary>What the tests know of M1 (<c>sino_01</c>), which is a file (content/quests/sino_01.quest, a script) and has no class</summary>
internal static class Newcomer
{
    public const string Id = "sino_01";
    public const uint Captain = 20355, Guard = 20354, WildDog = 101, RedPotion = 27001;
    public const int Dogs = 10;

    /// <summary>The smallest script of a quest: for the tests of the quests that come after it, which need it to be there and done</summary>
    /// <param name="id">The quest it stands for: the saved state of a player names it</param>
    /// <param name="person">Who gives it, and who hears that it is done</param>
    /// <param name="level">A line of the start, as <c>level 1 to 5</c></param>
    public static string Stub(string id, uint person, string title = "\"Um\" | \"One\"", string step = "hunt", uint monster = WildDog, string level = "") => $$"""
        // A quest that a test needs to be there.
        quest {{id}} {{title}}
        npc person = {{person}}
        monster prey = {{monster}}
        start {
            from person
            {{level}}
            offer {
                person: "Vai." | "Go."
            }
        }
        step {{step}} {
            goal kills: kill 1 prey "Caça" | "Hunt"
            back to person "Volta" | "Back"
            on talk person {
                if done {
                    finish {
                        yang 1
                    }
                }
            }
        }
        """;

    /// <summary>A file of content/quests, read from the repository</summary>
    public static string Shipped(string name)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "content", "quests", name))) dir = dir.Parent;
        return File.ReadAllText(Path.Combine(dir?.FullName ?? throw new FileNotFoundException(name), "content", "quests", name));
    }
}
