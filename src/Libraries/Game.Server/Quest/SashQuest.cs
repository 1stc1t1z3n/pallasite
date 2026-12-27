using Pallasite.API.Core.Models;
using Pallasite.API.Game.World;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.Quest;

/// <summary>The sash NPC (F2-04): asks which window and opens it (the original's quest opens it too)</summary>
[Quest]
public class SashQuest : Quest
{
    /// <summary>The NPC of the sash windows in the reference server data</summary>
    internal const uint SASH_NPC = 20406;

    public SashQuest(QuestState state, IPlayerEntity player) : base(state, player)
    {
    }

    public override void Init() => RegisterNpcClickEvent("Sash", SASH_NPC, TalkAsync, label: Texts.Quests.SashButton);

    private async Task TalkAsync(IPlayerEntity player, uint npcVid)
    {
        Text(Texts.Quests.SashIntro);
        Text(Texts.Quests.SashIntroAbsorb);
        var choice = await ChoiceAsync(false, Say(Texts.Quests.SashCombine), Say(Texts.Quests.SashAbsorb),
            Say(Texts.Quests.Close));
        Done(true);
        if (choice is 0 or 1 && player is PlayerEntity p && p.Map?.GetEntity(npcVid) is { } npc)
        {
            p.SashWindow.Open(p, npc, combination: choice == 0);
        }
    }
}
