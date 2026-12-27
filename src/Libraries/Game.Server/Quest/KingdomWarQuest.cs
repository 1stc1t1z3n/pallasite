using Microsoft.Extensions.DependencyInjection;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.World;
using Pallasite.Game.Extensions;
using Pallasite.Game.KingdomWar;
using Pallasite.Game.Persistence.Entities;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.Quest;

/// <summary>The Battle Administrator of the kingdom war (<c>npc</c> of kingdom-war.json)</summary>
[Quest]
public class KingdomWarQuest(QuestState state, IPlayerEntity player) : Quest(state, player)
{
    public override void Init()
    {
        var war = (Player as PlayerEntity)?.Services.GetService<KingdomWarService>();
        if (war is { IsOn: true, File: { } file }) RegisterNpcClickEvent("KingdomWar", file.Npc, TalkAsync, label: Texts.Quests.KingdomWarButton);
    }

    private async Task TalkAsync(IPlayerEntity player, uint npcVid)
    {
        if (player is not PlayerEntity asker) return;
        var war = asker.Services.GetRequiredService<KingdomWarService>();
        if (war.Current is null)
        {
            Text(Texts.KingdomWar.NotOpen.Format(Player.Language));
            Done();
            return;
        }

        Text(Texts.KingdomWar.Hello.Format(Player.Language));
        var go = await ChoiceAsync(false, Texts.KingdomWar.Go.Format(Player.Language), Texts.KingdomWar.Leave.Format(Player.Language)) == 0;
        Done(true);
        // asked again after the answer: he may have walked off, or been moved, while the window was open
        if (go && asker.Map?.GetEntity(npcVid) is { } npc && asker.IsNear(npc)) war.Enter(asker);
    }
}
