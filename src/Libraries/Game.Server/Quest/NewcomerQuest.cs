using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.World;

namespace Pallasite.Game.Quest;

/// <summary>
/// QC-01, M1 "Newcomer" (<c>sino_01</c>, docs/design/quests/chain-01-the-village-bell.md): the Captain sends the player to the Town Guard, who
/// gives five potions and asks for ten Wild Dogs; back at the Guard, the reward. The texts are in <c>quests/sino_01.json</c>.
/// </summary>
/// <remarks>
/// The states: none, <c>talk_guard</c> (the Captain was agreed with), <c>hunting</c> (the potions were given; flag <c>dogs</c> counts),
/// <c>done</c>. Every move is a step of the state (<see cref="Quest.CompleteAsync"/>), so the potions and the reward are given once, whatever
/// is clicked twice. Only the kills of the wild dog count that nobody called (<see cref="QuestEventArgs.Called"/>); the counter stops at the
/// total, and a player who leaves keeps it. The arrow follows the NPC of the step (QM-07); the arrival at the field is not here: it needs a point for each map, from the quest designer.
/// </remarks>
[Quest(Id, Texts = true, Npcs = [Captain, Guard])]
public sealed class NewcomerQuest(QuestState state, IPlayerEntity player) : Quest(state, player)
{
    public const string Id = "sino_01";
    public const uint Captain = 20355, Guard = 20354, WildDog = 101, RedPotion = 27001;
    public const int Dogs = 10;
    private const byte Potions = 5;
    private const uint ExperienceReward = 1_000, GoldReward = 1_000;

    protected override IReadOnlyList<QuestStep>? Steps => State.Name switch
    {
        "talk_guard" => [new(QuestStepKind.Person, "guard.step", 0, 1)],
        "hunting" when State.GetFlag("dogs") >= Dogs => [new(QuestStepKind.Monster, "dogs.step", Dogs, Dogs), new(QuestStepKind.Person, "guard.step", 0, 1)],
        "hunting" => [new(QuestStepKind.Monster, "dogs.step", State.GetFlag("dogs"), Dogs)],
        _ => null,
    };

    protected override uint? ArrowNpc => State.Name switch
    {
        "" => Captain,
        "talk_guard" => Guard,
        "hunting" when State.GetFlag("dogs") >= Dogs => Guard,
        _ => null,
    };

    public override void Init()
    {
        RegisterNpcClickEvent("Captain", Captain, (_, _) => CaptainAsync());
        RegisterNpcClickEvent("Guard", Guard, (_, _) => GuardAsync());
        // the event is a hint, not a count: the counter is the flag, raised before anything is awaited
        RegisterEvent(QuestEventKind.Kill, _ => CountKillAsync(), e => e is { Id: WildDog, Called: false });
    }

    private Task CountKillAsync()
    {
        if (State.Name == "hunting" && State.GetFlag("dogs") < Dogs) State.AddFlag("dogs", 1);
        return Task.CompletedTask;
    }

    private async Task CaptainAsync()
    {
        switch (State.Name)
        {
            case "":
                for (var i = 1; i <= 5; i++) Line($"captain.{i}");
                await NextAsync();
                for (var i = 6; i <= 10; i++) Line($"captain.{i}");
                var answer = await ChoiceAsync(false, Say("captain.yes.option"), Say("captain.no.option"));
                if (answer != 0) Line("captain.no");
                else if (!State.TryTransition("", "talk_guard")) Line("captain.again");
                break;
            case "done":
                Line("captain.done");
                break;
            default:
                Line("captain.again");
                break;
        }

        Done();
    }

    /// <summary>The side of the village where the dogs are, for the map the player is on: <c>guard.where.&lt;map&gt;</c>, or a plain line where the map has none</summary>
    private string WhereKey()
    {
        var key = $"guard.where.{Player.Map?.Name}";
        return Files?.Find(State.QuestId, key) is not null ? key : "guard.where";
    }

    private async Task GuardAsync()
    {
        switch (State.Name)
        {
            case "talk_guard":
                var given = await CompleteAsync("talk_guard", "hunting", new QuestReward(Items: [new QuestRewardItem(RedPotion, Potions)]));
                if (given == QuestRewardResult.Granted) for (var i = 1; i <= 7; i++)
                    {
                        Line($"guard.{i}");
                        if (i == 3) Line(WhereKey()); // after "bring down ten of them": on which side
                    }
                else Line(given == QuestRewardResult.NoSpace ? "guard.full" : "guard.busy");
                break;
            case "hunting":
                var left = Dogs - State.GetFlag("dogs");
                if (left > 0)
                {
                    Line("guard.left", left);
                    Line(WhereKey());
                    break;
                }

                var paid = await CompleteAsync("hunting", "done", new QuestReward(GoldReward, ExperienceReward));
                if (paid == QuestRewardResult.Granted) for (var i = 1; i <= 4; i++) Line($"guard.rewarded.{i}");
                else Line("guard.busy");
                break;
            case "done":
                Line("guard.done");
                break;
            default:
                Line("guard.early");
                break;
        }

        Done();
    }
}
