using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Players;
using Pallasite.API.Game.Types.Skills;
using Pallasite.API.Game.World;

namespace Pallasite.Game.Quest;

/// <summary>
/// QC-04, M4 "The Cracked Clapper" (<c>sino_04</c>, docs/design/quests/chain-01-the-village-bell.md): the Blacksmith asks for five Wolf Claws,
/// which the Alpha and Blue Wolves (and their second kinds, see <c>Game:Quests:SameMonster</c>) drop for whoever has the step; the player drags them onto him.
/// </summary>
/// <remarks>
/// States: none, <c>gather</c>, <c>done</c>; flag <c>claws</c> counts what was handed over. A handover reserves its claws in the counter before
/// anything is awaited, so two at one instant cannot take more than the five; the claws are taken from the bag by the server's own count
/// (never the packet's) and the reservation is undone when the take fails. What was not needed stays in the bag.
/// </remarks>
[Quest(Id, Texts = true, Npcs = [Smith])]
public sealed class CrackedClapperQuest(QuestState state, IPlayerEntity player) : Quest(state, player)
{
    public const string Id = "sino_04";
    public const uint Smith = 20016, Claw = 30028, AlphaWolf = 103, BlueWolf = 104;
    public const int Needed = 5, MinimumLevel = 6;
    public const double DropPercent = 20;
    private const uint ExperienceReward = 8_000, GoldReward = 5_000;
    public const uint LongSword = 20, LongBow = 2010, Dagger = 1001, Arrows = 8000, IronFan = 7010;

    /// <summary>What he gets with the reward: the weapon of his class, and of his path for the ninja (the dagger for the blade, the bow with 200 arrows)</summary>
    public static QuestRewardItem[] WeaponsOf(EPlayerClass job, ESkillGroup path) => job switch
    {
        EPlayerClass.NINJA when path == ESkillGroup.BRANCH_B => [new(LongBow), new(Arrows, 200)],
        EPlayerClass.NINJA => [new(Dagger)],
        EPlayerClass.SHAMAN => [new(IronFan)],
        _ => [new(LongSword)],
    };

    private bool CanStart => Player.Player.Level >= MinimumLevel && Player.Quests.Values.OfType<TwoPathsQuest>().Any(q => q.State.Name == "done");

    private bool Gathering() => State.Name == "gather" && State.GetFlag("claws") < Needed;

    protected override IReadOnlyList<QuestStep>? Steps => State.Name == "gather" ? [new(QuestStepKind.Item, "claws.step", Math.Min(Needed, State.GetFlag("claws")), Needed)] : null;

    public override void Init()
    {
        RegisterNpcClickEvent("Smith", Smith, (_, _) => TalkAsync(), _ => State.Name == "gather" || string.IsNullOrEmpty(State.Name) && CanStart); // done: the Smith has the next quest to offer
        RegisterNpcGiveEvent("Smith", Smith, (_, item, count) => HandOverAsync(item, count), (_, item, _) => State.Name == "gather" && item.ItemId == Claw);
        RegisterDrop(AlphaWolf, Claw, DropPercent, Needed, Gathering);
        RegisterDrop(BlueWolf, Claw, DropPercent, Needed, Gathering);
    }

    private async Task TalkAsync()
    {
        switch (State.Name)
        {
            case "":
                if (!State.TryTransition("", "gather")) break;
                for (var i = 1; i <= 6; i++) Line($"smith.{i}");
                await NextAsync();
                for (var i = 7; i <= 9; i++) Line($"smith.{i}");
                break;
            case "gather":
                await FinishAsync(); // all five may already have been handed over while the reward waited for room
                break;
            default:
                break;
        }

        Done();
    }

    private async Task HandOverAsync(ItemInstance item, byte count)
    {
        var missing = Needed - State.GetFlag("claws");
        // the client drags a stack with a count of one: the step takes what it still lacks from the stack in one go, whatever count came
        _ = count;
        var take = Math.Min((int)item.Count, missing);
        if (take <= 0)
        {
            Done();
            return;
        }

        State.AddFlag("claws", take); // before the first await: a second handover at this instant sees the five as taken
        var taken = false;
        try
        {
            taken = await Player.TakeItemAsync(item, (byte)take);
        }
        finally
        {
            if (!taken) State.AddFlag("claws", -take); // refused or thrown (a refused write): the bag has the stack, so the count must not keep them
        }

        if (!taken)
        {
            Done();
            return;
        }

        await FinishAsync();
        Done();
    }

    private async Task FinishAsync()
    {
        var left = Needed - State.GetFlag("claws");
        if (left > 0)
        {
            Line("smith.left", left);
            return;
        }

        var paid = await CompleteAsync("gather", "done", new QuestReward(GoldReward, ExperienceReward, WeaponsOf(Player.Player.PlayerClass.GetClass(), Player.Player.SkillGroup)));
        if (paid == QuestRewardResult.Granted) for (var i = 1; i <= 5; i++) Line($"smith.rewarded.{i}");
        else Line(paid == QuestRewardResult.NoSpace ? "smith.full" : "smith.busy");
    }
}
