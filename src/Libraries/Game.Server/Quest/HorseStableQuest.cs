using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.World;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.Quest;

/// <summary>
/// The Stable Boy (<see cref="HorseOptions.StableBoyVnum"/>): a click shows what a ticket costs, and the answer asks everything again before
/// any yang is taken (<see cref="PlayerEntity.HireHorse"/>): near the NPC, level, no horse of his own, no ticket running, the yang.
/// docs/design/horse.md, piece 4
/// </summary>
[Quest]
internal sealed class HorseStableQuest(QuestState state, IPlayerEntity player) : Quest(state, player)
{
    public override void Init()
    {
        if (Player is not PlayerEntity p) return;
        RegisterNpcClickEvent(Say(Texts.Horse.StableName), p.HorseOptions.StableBoyVnum, TalkAsync);
    }

    private async Task TalkAsync(IPlayerEntity player, uint vid)
    {
        if (player is not PlayerEntity p || p.Map?.GetEntity(vid) is not { } npc || !p.IsNear(npc)) return;
        var o = p.HorseOptions;
        Text(Texts.Horse.StableHello, Math.Max(1, o.TicketSeconds / 60), o.TicketMinLevel);
        var choice = await ChoiceAsync(false, Say(Texts.Horse.StableHire, o.TicketPrice), Say(Texts.Horse.StableRevive), Say(Texts.Horse.StableClose));
        Done(true);
        if (choice > 1) return;
        // the answer took time: near, and everything is asked again
        if (p.Map?.GetEntity(vid) is not { } still || !p.IsNear(still))
        {
            return;
        }

        if (choice == 1)
        {
            if (await p.ReviveHorseAsync() is { } no) p.SendText(no);
            return;
        }

        if (p.HireHorse(out var argument) is { } why) p.SendText(why, argument);
    }
}
