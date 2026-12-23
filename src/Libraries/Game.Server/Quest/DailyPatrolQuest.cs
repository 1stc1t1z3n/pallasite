using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.World;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.Quest;

/// <summary>
/// QC-08, D1 "The Dusk Patrol" (<c>sino_d1</c>, docs/design/quests/chain-01-the-village-bell.md): once a day the Captain asks for thirty wolves of the
/// player's level (chosen when he accepts), and pays a part of the experience missing for the next level, yang and five Red Potions (M).
/// </summary>
/// <remarks>
/// States: none, <c>run</c> (flags <c>kind</c>, the monster, and <c>kills</c>), <c>rest</c> (done once at least). The day it was last finished is the flag
/// <c>day</c>, saved with the end of the round in the same unit (QM-08): the quest is open when that day is before today, which changes at the daily reset
/// (06:00 in Lisbon). A round that was accepted and not finished is kept, also over a reset, and counts for the day it ends on.
/// </remarks>
[Quest(Id, Texts = true, Npcs = [Captain])]
public sealed class DailyPatrolQuest(QuestState state, IPlayerEntity player) : Quest(state, player)
{
    public const string Id = "sino_d1";
    public const uint Captain = 20355, BlueAlpha = 105, GreyWolf = 106, GreyAlpha = 107, WildBoar = 109, RedPotion = 27002;
    public const int Kills = 30;
    private const uint GoldReward = 2_000;
    private const byte Potions = 5;
    private const ulong PercentOfTheMissing = 5;

    /// <summary>The monster of a round by the level at which it is accepted</summary>
    public static uint MonsterOf(int level) => level switch { <= 12 => BlueAlpha, <= 15 => GreyWolf, _ => GreyAlpha };

    private bool CanStart => Player.Quests.Values.OfType<BellRingsQuest>().Any(q => q.State.Name == "done");

    protected override bool HasLetter => State.Name == "run";

    protected override IReadOnlyList<QuestStep>? Steps => State.Name == "run" ? [new(QuestStepKind.Monster, "round.step", Math.Min(Kills, State.GetFlag("kills")), Kills)] : null;

    public override void Init()
    {
        RegisterNpcClickEvent("Captain", Captain, (_, _) => TalkAsync(), _ => State.Name == "run" || State.Name is "" or "rest" && CanStart);
        RegisterEvent(QuestEventKind.Kill, _ => CountAsync(), e => e.Called == false && State.Name == "run" && Counts(e.Id));
    }

    // the Wild Boar counts as the Alpha Blue Wolf at the levels that hunt it (the second kinds are mapped to the first by Game:Quests:SameMonster)
    private bool Counts(uint monster) => monster == (uint)State.GetFlag("kind") || State.GetFlag("kind") == BlueAlpha && monster == WildBoar;

    private Task CountAsync()
    {
        if (State.GetFlag("kills") < Kills) State.AddFlag("kills", 1);
        return Task.CompletedTask;
    }

    private async Task TalkAsync()
    {
        if (State.Name == "run")
        {
            await FinishAsync();
        }
        else if (!OpenAgain("day"))
        {
            Line("patrol.today");
        }
        else
        {
            var from = State.Name; // taken before the wait: the state it was when he was asked
            var kind = MonsterOf(Player.Player.Level);
            Line("patrol.1", Say($"mob.{kind}"));
            Line("patrol.2");
            // state and flags move in one step: nobody sees the round without its monster
            if (await ChoiceAsync(false, Say("opt.yes"), Say("opt.no")) == 0) State.TryTransition(from, "run", ("kills", 0), ("kind", (int)kind));
        }

        Done();
    }

    private async Task FinishAsync()
    {
        var left = Kills - State.GetFlag("kills");
        if (left > 0)
        {
            Line("patrol.left", left);
            return;
        }

        var experience = (uint)((Player as PlayerEntity)?.ExperienceMissing() * PercentOfTheMissing / 100 ?? 0);
        var paid = await CompleteAsync("run", "rest", new QuestReward(GoldReward, experience, [new(RedPotion, Potions)]), () => MarkToday("day"));
        Line(paid == QuestRewardResult.Granted ? "patrol.done" : paid == QuestRewardResult.NoSpace ? "patrol.full" : "patrol.busy");
    }
}
