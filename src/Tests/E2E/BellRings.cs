using Pallasite.API.Game.Types;

namespace E2E;

/// <summary>What the tests know of M7 (<c>sino_07</c>), which is a file (content/quests/sino_07.quest.json) and has no class</summary>
internal static class BellRings
{
    public const string Id = "sino_07";
    public const uint Smith = 20016, Captain = 20355, AlphaGreyWolf = 107, RedPotion = 27002, BluePotion = 27005;
    public const int Wolves = 15, MinimumLevel = 16;

    public static string BellFlag(EEmpire empire) => $"sino_tocado_{(byte)empire}";
}
