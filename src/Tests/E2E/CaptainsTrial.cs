using Pallasite.Game.Quest;
using Pallasite.Game.World.Entities;

namespace E2E;

/// <summary>What the tests know of M6 (<c>sino_06</c>), which is a file (content/quests/sino_06.quest.json) and has no class</summary>
internal static class CaptainsTrial
{
    public const string Id = "sino_06";
    public const uint Captain = 20355, GreyWolf = 106, Cape = 70038;
    public const int MinimumLevel = 12;

    /// <summary>The player's quest of this id, of a class or of a file</summary>
    public static Quest QuestOf(this PlayerEntity player, string id) => player.Quests.Values.OfType<Quest>().Single(q => q.State.QuestId == id);
}
