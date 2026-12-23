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
        // the button is chosen when the player clicks, in the language he has then (not the one of the login)
        RegisterNpcClickEvent("Storage", STOREKEEPER, TalkAsync, label: Texts.Storage.ButtonName);
        RegisterNpcClickEvent("StorageVillage", STOREKEEPER_VILLAGE, TalkAsync, label: Texts.Storage.ButtonName);
    }

    private async Task TalkAsync(IPlayerEntity player, uint npcVid)
    {
        Text(Texts.Quests.StorekeeperIntro);
        var choice = await ChoiceAsync(false, Say(Texts.Quests.StorekeeperOpen), Say(Texts.Quests.Close));
        Done(true);
        if (choice == 0 && player is PlayerEntity p && p.Map?.GetEntity(npcVid) is { } npc)
        {
            p.Storage.Open(p, npc);
        }
    }
}
