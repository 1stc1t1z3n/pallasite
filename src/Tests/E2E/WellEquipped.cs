using Pallasite.API.Game.Types.Players;

namespace E2E;

/// <summary>What the tests know of M2 (<c>sino_02</c>), which is a file (content/quests/sino_02.quest, a script) and has no class</summary>
internal static class WellEquipped
{
    public const string Id = "sino_02";
    public const uint Store = 9003, ArmorSeller = 9002;

    /// <summary>The smallest valid M2, for the tests of the quests that come after it and need it to be done</summary>
    public const string StubTexts = """{ "back": { "pt": "Volta.", "en": "Back." }, "w.step": { "pt": "Cães", "en": "Dogs" } }""";

    public const string StubFile = """{ "format": 1, "id": "sino_02", "npcs": { "store": 9003 }, "start": { "npc": "store" }, "steps": [{ "id": "buy", "kind": "kill", "monsters": [101], "count": 1, "shows": { "text": "w.step", "kind": "monster" }, "turnIn": { "npc": "store", "text": "back" } }] }""";

    /// <summary>The helmet of each class (all level 0)</summary>
    public static uint HelmetOf(EPlayerClass job) => job switch
    {
        EPlayerClass.WARRIOR => 12200,
        EPlayerClass.NINJA => 12340,
        EPlayerClass.SURA => 12480,
        _ => 12620,
    };
}
