using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.World;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.Quest;

/// <summary>
/// The Stable Boy (<see cref="HorseOptions.StableBoyVnum"/>): a click offers the ticket and the revival of a dead horse; each answer asks everything again
/// before any yang is taken. Also the name of his own called horse. Services: nothing is saved. The test of the first horse is a quest, <c>horse.quest</c>
/// </summary>
[Quest("stable")]
internal sealed class HorseStableQuest(QuestState state, IPlayerEntity player) : Quest(state, player)
{
    public override void Init()
    {
        if (Player is not PlayerEntity p) return;
        RegisterNpcClickEvent(Say(Texts.Horse.StableName), p.HorseOptions.StableBoyVnum, TalkAsync);
        // his own called horse: with Horse Sugar in the bag a click offers the name (the handler sends it here); otherwise a click mounts
        for (byte kind = 0; kind < 3; kind++)
        {
            for (var coat = 0; coat < 3; coat++) RegisterNpcClickEvent(Say(Texts.Horse.NameMenu), HorseRules.MountVnum((byte)(kind * 10 + 1), coat), HorseTalkAsync);
        }
    }

    private async Task TalkAsync(IPlayerEntity player, uint vid)
    {
        if (player is not PlayerEntity p || p.Map?.GetEntity(vid) is not { } npc || !p.IsNear(npc)) return;
        var o = p.HorseOptions;
        Text(Texts.Horse.StableHello, Math.Max(1, o.TicketSeconds / 60), o.TicketMinLevel);
        // what the Stable Boy offers now: each is asked again at the answer
        var actions = new List<(string Label, Func<PlayerEntity, Task> Run)>();
        if (p.Player.HorseLevel == 0) actions.Add((Say(Texts.Horse.StableHire, o.TicketPrice), HireAsync));
        if (p.Player.HorseLevel > 0) actions.Add((Say(Texts.Horse.StableRevive), async p2 =>
        {
            if (await p2.ReviveHorseAsync() is { } no) p2.SendText(no);
        }));
        var choice = await ChoiceAsync(false, [.. actions.Select(a => a.Label), Say(Texts.Horse.StableClose)]);
        Done(true);
        if (choice >= actions.Count) return;
        // the answer took time: near, and everything is asked again
        if (p.Map?.GetEntity(vid) is not { } still || !p.IsNear(still)) return;
        await actions[choice].Run(p);
    }

    /// <summary>His own horse clicked, with the sugar in the bag: ride or give it a name; the answer asks everything again</summary>
    private async Task HorseTalkAsync(IPlayerEntity player, uint vid)
    {
        if (player is not PlayerEntity p || p.CalledHorse is not { } horse || horse.Vid != vid || !p.IsNear(horse)) return;
        var current = p.ShownHorseName;
        Text(current is null ? Say(Texts.Horse.NameNone) : Say(Texts.Horse.NameNow, current));
        var choice = await ChoiceAsync(false, Say(Texts.Horse.NameRide), Say(Texts.Horse.NameMenu), Say(Texts.Horse.StableClose));
        if (choice == 1)
        {
            var name = await InputAsync();
            Done(true);
            if (await p.NameHorseAsync(name.Trim()) is { } why) p.SendText(why);
            return;
        }

        Done(true);
        if (choice == 0 && p.GetOnHorse() is { } no) p.SendText(no);
    }

    private static Task HireAsync(PlayerEntity p)
    {
        if (p.HireHorse(out var argument) is { } why) p.SendText(why, argument);
        return Task.CompletedTask;
    }
}
