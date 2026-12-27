namespace E2E;

/// <summary>What the tests know of M3 (<c>sino_03</c>), which is a file (content/quests/sino_03.quest, a script) and has no class</summary>
internal static class TwoPaths
{
    public const string Id = "sino_03";
    public const uint OldWoman = 9006, Wolf = 102, BluePotion = 27004;
    public const int Wolves = 15, MinimumLevel = 5;

    /// <summary>The smallest valid M3, for the tests of the quests that come after it and need it to be done</summary>
    public static string Stub => Newcomer.Stub(Id, OldWoman);
}
