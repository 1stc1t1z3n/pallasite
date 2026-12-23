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
        RegisterNpcClickEvent(Say(Texts.Storage.ButtonName), STOREKEEPER, TalkAsync);
        RegisterNpcClickEvent(Say(Texts.Storage.ButtonName), STOREKEEPER_VILLAGE, TalkAsync);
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
