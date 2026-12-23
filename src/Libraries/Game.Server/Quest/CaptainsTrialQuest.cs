using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Players;
using Pallasite.API.Game.World;

namespace Pallasite.Game.Quest;

/// <summary>
/// QC-06, M6 "The Captain's Trial" (<c>sino_06</c>, docs/design/quests/chain-01-the-village-bell.md): finish one duel against another player and
/// kill twenty Grey Wolves, in any order; the Captain pays with experience, yang and five Capes of Valor.
/// </summary>
/// <remarks>
/// States: none, <c>run</c> (flags <c>duel</c>, 0 or 1, and <c>wolves</c>), <c>done</c>. One duel counts, won or lost, against a character of another
/// account with level 10 or more (a duel with a friend of the same account earns nothing); the event only comes from a death inside a duel,
/// not from leaving one. Both kinds of the Grey Wolf count (<c>Game:Quests:SameMonster</c>), the ones that nobody called.
/// </remarks>
[Quest(Id, Texts = true, Npcs = [Captain])]
public sealed class CaptainsTrialQuest(QuestState state, IPlayerEntity player) : Quest(state, player)
{
    public const string Id = "sino_06";
    public const uint Captain = 20355, GreyWolf = 106, Cape = 70038;
    public const int Wolves = 20, MinimumLevel = 12, OpponentLevel = 10;
    private const uint ExperienceReward = 30_000, GoldReward = 12_000;
    private const byte Capes = 5;

    protected override IReadOnlyList<QuestStep>? Steps => State.Name == "run"
        ? [new(QuestStepKind.Duel, "duel.step", State.GetFlag("duel") != 0 ? 1 : 0, 1), new(QuestStepKind.Monster, "wolves.step", Math.Min(Wolves, State.GetFlag("wolves")), Wolves)]
        : null;

    private bool CanStart => Player.Quests.Values.OfType<FallenStoneQuest>().Any(q => q.State.Name == "done");

    public override void Init()
    {
        RegisterNpcClickEvent("Captain", Captain, (_, _) => TalkAsync(), _ => State.Name == "run" || string.IsNullOrEmpty(State.Name) && CanStart);
        RegisterEvent(QuestEventKind.DuelEnd, DuelAsync, e => e.Other is not null);
        RegisterEvent(QuestEventKind.Kill, _ => CountAsync(), e => e is { Id: GreyWolf, Called: false });
    }

    private Task DuelAsync(QuestEventArgs e)
    {
        if (State.Name == "run" && State.GetFlag("duel") == 0 && e.Other!.Player.Level >= OpponentLevel &&
            e.Other.Player.AccountId != Player.Player.AccountId) State.SetFlag("duel", 1);
        return Task.CompletedTask;
    }

    private Task CountAsync()
    {
        if (State.Name == "run" && State.GetFlag("wolves") < Wolves) State.AddFlag("wolves", 1);
        return Task.CompletedTask;
    }

    private async Task TalkAsync()
    {
        switch (State.Name)
        {
            case "":
                if (Player.Player.Level < MinimumLevel) // the Captain answers as soon as M5 is done: under the level, it says so and nothing starts
                {
                    Line("trial.green");
                    break;
                }

                if (!State.TryTransition("", "run")) break;
                for (var i = 1; i <= 6; i++) Line($"trial.{i}");
                await NextAsync();
                for (var i = 7; i <= 9; i++) Line($"trial.{i}");
                break;
            default:
                await FinishAsync();
                break;
        }

        Done();
    }

    private async Task FinishAsync()
    {
        var duel = State.GetFlag("duel") != 0;
        var left = Wolves - State.GetFlag("wolves");
        if (!duel || left > 0)
        {
            if (!duel) Line("trial.noduel");
            if (left > 0) Line("trial.left", left);
            return;
        }

        var paid = await CompleteAsync("run", "done", new QuestReward(GoldReward, ExperienceReward, [new(Cape, Capes)]));
        if (paid == QuestRewardResult.Granted) for (var i = 1; i <= 4; i++) Line($"trial.rewarded.{i}");
        else Line(paid == QuestRewardResult.NoSpace ? "trial.full" : "trial.busy");
    }
}
