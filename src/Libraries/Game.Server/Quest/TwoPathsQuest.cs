using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Extensions;
using Pallasite.API.Game.Types.Players;
using Pallasite.API.Game.Types.Skills;
using Pallasite.API.Game.World;
using Pallasite.Game.Extensions;
using Pallasite.Game.PlayerUtils;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.Quest;

/// <summary>
/// QC-03, M3 "The Two Paths" (<c>sino_03</c>, docs/design/quests/chain-01-the-village-bell.md): the Old Woman makes the player choose the
/// skill path (once, with a confirmation; whoever chose with <c>/skillgroup</c> skips it), asks for a point in a skill, and for 15 wolves.
/// </summary>
/// <remarks>
/// States: none, <c>skill</c> (the path is chosen: put a point), <c>hunt</c> (the skill was raised; flag <c>wolves</c> counts), <c>done</c>.
/// The group is set after the last answer looked again at the player, and the step is taken only when it holds (a refusal leaves him where he was; in "skill" with no group he can choose again). Only wolves that nobody called count.
/// The first step of the design, the letter at level 5, is not built (QM-06).
/// </remarks>
[Quest(Id, Texts = true, Npcs = [OldWoman])]
public sealed class TwoPathsQuest(QuestState state, IPlayerEntity player) : Quest(state, player)
{
    public const string Id = "sino_03";
    public const uint OldWoman = 9006, Wolf = 102, BluePotion = 27004;
    public const int Wolves = 15, MinimumLevel = 5;
    private const uint ExperienceReward = 3_000, GoldReward = 3_000;
    private const byte Potions = 5;

    private static string KeyOf(EPlayerClass job) => job switch
    {
        EPlayerClass.WARRIOR => "warrior",
        EPlayerClass.NINJA => "ninja",
        EPlayerClass.SURA => "sura",
        _ => "shaman",
    };

    /// <summary>M2 is done and he has the level: only then does the Old Woman speak to a player who has not begun</summary>
    private bool CanStart => Player.Player.Level >= MinimumLevel && Player.Quests.Values.OfType<WellEquippedQuest>().Any(q => q.State.Name == "done");

    protected override IReadOnlyList<QuestStep>? Steps => State.Name == "hunt" ? [new(QuestStepKind.Monster, "wolves.step", Math.Min(Wolves, State.GetFlag("wolves")), Wolves)] : null;

    protected override uint? ArrowNpc => State.Name switch
    {
        "" when CanStart => OldWoman,
        "skill" when (byte)Player.Player.SkillGroup == 0 => OldWoman,
        "hunt" when State.GetFlag("wolves") >= Wolves => OldWoman,
        _ => null,
    };

    public override void Init()
    {
        RegisterNpcClickEvent("OldWoman", OldWoman, (_, vid) => TalkAsync(vid), _ => !string.IsNullOrEmpty(State.Name) || CanStart);
        RegisterEvent(QuestEventKind.SkillUp, _ => RaisedAsync());
        RegisterEvent(QuestEventKind.Kill, _ => CountAsync(), e => e is { Id: Wolf, Called: false });
    }

    private Task RaisedAsync()
    {
        State.TryTransition("skill", "hunt");
        return Task.CompletedTask;
    }

    private Task CountAsync()
    {
        if (State.Name == "hunt" && State.GetFlag("wolves") < Wolves) State.AddFlag("wolves", 1);
        return Task.CompletedTask;
    }

    private async Task TalkAsync(uint vid)
    {
        switch (State.Name)
        {
            case "":
                await ChooseAsync(vid);
                return;
            case "skill" when (byte)Player.Player.SkillGroup == 0: // the step was taken but no group is set: he chooses again
                await ChooseAsync(vid);
                return;
            case "skill":
                Skill();
                break;
            case "hunt":
                await HuntAsync();
                break;
            default:
                Line("idosa.done");
                break;
        }

        Done();
    }

    private void Skill()
    {
        for (var i = 1; i <= 4; i++) Line($"idosa.skill.{i}");
    }

    /// <summary>
    /// What the answers of the dialog took time to change, looked at again after the last one (as the founding of a guild does): alive, no trade,
    /// shop or warp, near the Old Woman, the level, and no group yet
    /// </summary>
    private bool Holds(uint vid) =>
        Player is PlayerEntity p && p.WhyNot(Activity.Found) is null or { Reason: Reason.Dialog } && p.WarpTo is null &&
        p.Map?.GetEntity(vid) is { } npc && npc.Map == p.Map && Player.DistanceTo(npc) <= SashWindow.MAX_DISTANCE &&
        p.Player.Level >= MinimumLevel && (byte)p.Player.SkillGroup == 0;

    private async Task ChooseAsync(uint vid)
    {
        if ((byte)Player.Player.SkillGroup != 0) // chose already, with /skillgroup
        {
            if (State.TryTransition("", "skill")) Skill();
            Done();
            return;
        }

        for (var i = 1; i <= 5; i++) Line($"idosa.{i}");
        await NextAsync();
        var path = KeyOf(Player.Player.PlayerClass.GetClass());
        Line("idosa.ask");
        if (Player is PlayerEntity { } client && client.OfferSkillPath(vid))
        {
            Done(); // our client's window takes the choice; the quest steps on at the next talk, as for whoever chose before
            return;
        }

        var group = await ChoiceAsync(false, Say($"path.{path}.option1"), Say($"path.{path}.option2"), Say("idosa.unsure.option"));
        if (group > 1)
        {
            Line("idosa.wait");
            Done();
            return;
        }

        Line("idosa.confirm", Say($"path.{path}.option{group + 1}"));
        if (await ChoiceAsync(false, Say("idosa.sure.option"), Say("idosa.think.option")) != 0)
        {
            Line("idosa.wait");
            Done();
            return;
        }

        // after the last answer: the group first, the step only when it holds. A refusal leaves the step where it was
        if (Holds(vid))
        {
            Player.Skills.SetSkillGroup(group == 0 ? ESkillGroup.BRANCH_A : ESkillGroup.BRANCH_B);
            if ((byte)Player.Player.SkillGroup != 0)
            {
                if (string.IsNullOrEmpty(State.Name)) State.TryTransition("", "skill");
                Skill();
                Done();
                return;
            }
        }

        Line("idosa.busy");
        Done();
    }

    private async Task HuntAsync()
    {
        var left = Wolves - State.GetFlag("wolves");
        if (left > 0)
        {
            Line("idosa.left", left);
            return;
        }

        var paid = await CompleteAsync("hunt", "done", new QuestReward(GoldReward, ExperienceReward, [new QuestRewardItem(BluePotion, Potions)]));
        if (paid == QuestRewardResult.Granted) for (var i = 1; i <= 4; i++) Line($"idosa.rewarded.{i}");
        else Line(paid == QuestRewardResult.NoSpace ? "idosa.full" : "idosa.busy");
    }
}
