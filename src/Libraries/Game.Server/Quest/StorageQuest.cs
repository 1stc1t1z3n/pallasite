using Pallasite.API.Core.Models;
using Pallasite.API.Game.World;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.Quest;

/// <summary>The storekeeper NPCs (S2-60): they open the storage of the account; the client then asks for the password</summary>
[Quest]
public class StorageQuest : Quest
{
    /// <summary>The storekeepers of the villages</summary>
    internal const uint STOREKEEPER = 9005, STOREKEEPER_VILLAGE = 20007;

    public StorageQuest(QuestState state, IPlayerEntity player) : base(state, player)
    {
    }

    public override void Init()
    {
        RegisterNpcClickEvent("Storage", STOREKEEPER, TalkAsync);
        RegisterNpcClickEvent("StorageVillage", STOREKEEPER_VILLAGE, TalkAsync);
    }

    private async Task TalkAsync(IPlayerEntity player, uint npcVid)
    {
        Text("I keep what you cannot carry, for every character of your account.");
        var choice = await ChoiceAsync(false, "Open the storage", "Close");
        Done(true);
        if (choice == 0 && player is PlayerEntity p && p.Map?.GetEntity(npcVid) is { } npc)
        {
            p.Storage.Open(p, npc);
        }
    }
}
