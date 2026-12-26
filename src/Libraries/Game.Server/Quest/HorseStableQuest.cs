using Microsoft.Extensions.DependencyInjection;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.World;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.Quest;

/// <summary>
/// The Stable Boy (<see cref="HorseOptions.StableBoyVnum"/>): a click offers the ticket, the revival of a dead horse and the test of the first
/// horse; each answer asks everything again before any yang is taken. The test (piece 8, docs/design/horse.md): at the level of
/// <see cref="HorseOptions.FirstLevel"/>, so many kills of one monster in so many minutes, his own only; then the price is paid, the seal is made a day
/// later (a saved time, not a timer: a logout does not stop it) and the bag must have room for it, or it waits.
/// </summary>
/// <remarks>
/// The states: none, <c>testing</c> (flags <c>kills</c> and <c>until</c>), <c>making</c> (flag <c>ready</c>), <c>done</c>. The times are seconds
/// since 2026-01-01 (an int holds them to 2094).
/// </remarks>
[Quest("horse")]
internal sealed class HorseStableQuest(QuestState state, IPlayerEntity player) : Quest(state, player)
{
    private static readonly DateTimeOffset Epoch = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    public override void Init()
    {
        if (Player is not PlayerEntity p) return;
        RegisterNpcClickEvent(Say(Texts.Horse.StableName), p.HorseOptions.StableBoyVnum, TalkAsync);
        // his own called horse: with Horse Sugar in the bag a click offers the name (the handler sends it here); otherwise a click mounts
        for (byte kind = 0; kind < 3; kind++)
        {
            for (var coat = 0; coat < 3; coat++) RegisterNpcClickEvent(Say(Texts.Horse.NameMenu), HorseRules.MountVnum((byte)(kind * 10 + 1), coat), HorseTalkAsync);
        }

        // the event is a hint, not a count: only his own kill of the monster of the test, while it runs
        RegisterEvent(QuestEventKind.Kill, _ => KillAsync(), e => e is { Own: true, Called: false } && State.Name == "testing" && e.Id == p.HorseOptions.FirstTestMonster);
    }

    /// <summary>The test's line in the quest page: the monster to kill, by name, and how many are done of how many</summary>
    protected override IReadOnlyList<QuestStep>? Steps
    {
        get
        {
            if (State.Name != "testing" || Player is not PlayerEntity p) return null;
            var total = Math.Max(1, p.HorseOptions.FirstTestKills);
            var name = p.Services.GetService<IMonsterManager>()?.GetMonster(p.HorseOptions.FirstTestMonster)?.TranslatedName;
            return [new(QuestStepKind.Monster, "kills.step", Math.Min(State.GetFlag("kills"), total), total, string.IsNullOrEmpty(name) ? "?" : name)];
        }
    }

    private int Now => (int)(((PlayerEntity)Player).UtcNow - Epoch).TotalSeconds;

    private Task KillAsync()
    {
        var p = (PlayerEntity)Player;
        var o = p.HorseOptions;
        if (State.GetFlag("kills") >= o.FirstTestKills)
        {
            // passed already: a later kill, in time or not, takes nothing back
        }
        else if (Now > State.GetFlag("until"))
        {
            Fail(p);
        }
        else
        {
            var kills = State.AddFlag("kills", 1);
            p.SendText(kills >= o.FirstTestKills ? Texts.Horse.TestPassed : Texts.Horse.TestProgress, kills, o.FirstTestKills);
        }

        return Task.CompletedTask;
    }

    private void Fail(PlayerEntity p)
    {
        State.SetFlag("kills", 0);
        State.SetFlag("until", 0);
        State.SetName("");
        p.SendText(Texts.Horse.TestFailed);
    }

    private async Task TalkAsync(IPlayerEntity player, uint vid)
    {
        if (player is not PlayerEntity p || p.Map?.GetEntity(vid) is not { } npc || !p.IsNear(npc)) return;
        var o = p.HorseOptions;
        Text(Texts.Horse.StableHello, Math.Max(1, o.TicketSeconds / 60), o.TicketMinLevel);
        // what the Stable Boy offers now: each is asked again at the answer
        var actions = new List<(string Label, Func<PlayerEntity, Task> Run)>();
        if (p.Player.HorseLevel == 0) actions.Add((Say(Texts.Horse.StableHire, o.TicketPrice), HireAsync));
        if (State.Name == "making") actions.Add((Say(Texts.Horse.StableSeal), TakeSealAsync));
        else if (State.Name == "testing") actions.Add((Say(Texts.Horse.StableTestOpen), TestAsync));
        else if (string.IsNullOrEmpty(State.Name) && p.Player.HorseLevel == 0) actions.Add((Say(Texts.Horse.StableTest), TestAsync));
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

    private Task TestAsync(PlayerEntity p)
    {
        var o = p.HorseOptions;
        if (State.Name == "testing")
        {
            // the moment of the last kill counts, not the one of this talk: a test passed in time stays passed
            if (State.GetFlag("kills") >= o.FirstTestKills) Order(p);
            else if (Now > State.GetFlag("until")) Fail(p);
            else p.SendText(Texts.Horse.TestProgress, State.GetFlag("kills"), o.FirstTestKills);
            return Task.CompletedTask;
        }

        if (p.Player.HorseLevel > 0) p.SendText(Texts.Horse.TestOwn);
        else if (p.GetPoint(Pallasite.API.Game.Types.Entities.EPoint.LEVEL) < o.FirstLevel) p.SendText(Texts.Horse.TestNeedLevel, o.FirstLevel);
        else if (p.Player.Gold < o.FirstPrice) p.SendText(Texts.Horse.TestNeedYang, o.FirstPrice);
        else if (State.TryTransition("", "testing"))
        {
            State.SetFlag("kills", 0);
            State.SetFlag("until", Now + o.FirstTestMinutes * 60);
            p.SendText(Texts.Horse.TestStarted, o.FirstTestKills, o.FirstTestMinutes);
        }

        return Task.CompletedTask;
    }

    /// <summary>The test is passed: the price is taken and the state moves in one write unit, no await between the questions and the change</summary>
    private void Order(PlayerEntity p)
    {
        var o = p.HorseOptions;
        if (p.Dead || !p.CanReceiveReward || p.RewardPending) return;
        if (p.Player.Gold < o.FirstPrice)
        {
            p.SendText(Texts.Horse.TestNeedYang, o.FirstPrice);
            return;
        }

        using (p.BeginWriteUnit())
        using (MoveScope.Begin(MoveReason.Quest))
        {
            if (o.FirstPrice > 0) p.ChangeYang(-o.FirstPrice);
            State.SetFlag("ready", Now + o.SealHours * 3600);
            State.SetFlag("paid", o.FirstPrice); // what comes back, whatever the option says by then
            State.SetFlag("kills", 0);
            State.SetFlag("until", 0);
            State.SetName("making");
            p.SavePlayerSnapshot(); // queued, in the same unit
        }

        p.SendText(Texts.Horse.TestPaid, o.SealHours);
    }

    private async Task TakeSealAsync(PlayerEntity p)
    {
        var left = State.GetFlag("ready") - Now;
        if (left > 0)
        {
            p.SendText(Texts.Horse.SealWait, (left + 3599) / 3600);
            return;
        }

        // a day went by: he may have a horse by another way meanwhile, and the first one would reset its level and bars; the price goes back
        if (p.Player.HorseLevel > 0)
        {
            var paid = State.GetFlag("paid");
            if (YangLimit.RefusesAdding(p.Player.Gold, paid))
            {
                p.SendText(Texts.Horse.SealYangFull, paid); // nothing is lost: it waits until he holds less
                return;
            }

            using (p.BeginWriteUnit())
            using (MoveScope.Begin(MoveReason.Quest))
            {
                if (paid > 0) p.ChangeYang(paid);
                State.SetName("done");
                p.SavePlayerSnapshot();
            }

            p.SendText(Texts.Horse.SealHasHorse, paid);
            return;
        }

        var result = await CompleteAsync("making", "done", new QuestReward(Items: [new QuestRewardItem(HorseRules.SealOf(1))]), alongside: () => p.GiveHorse(1));
        p.SendText(result switch
        {
            QuestRewardResult.Granted => Texts.Horse.SealGiven,
            QuestRewardResult.NoSpace => Texts.Horse.SealNoRoom,
            _ => Texts.Horse.TicketBusy,
        });
    }
}
