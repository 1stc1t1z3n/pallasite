using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Players;
using Pallasite.API.Game.Types.Skills;
using Pallasite.API.Game.World;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.Quest.Files;

/// <summary>
/// The one class that runs a quest definition (docs/design/quests/quests-from-files.md): the same state (a name that is a step id, and flags named by the
/// steps), the same events and the same reward as the quests written in C#. It holds nothing of its own beyond the definition, which every player shares.
/// </summary>
internal sealed class FileQuest(QuestState state, IPlayerEntity player, QuestDefinition definition) : Quest(state, player)
{
    public QuestDefinition Definition => definition;

    public override void Init()
    {
        var npcs = new HashSet<string>(StringComparer.Ordinal);
        foreach (var name in definition.Start.Npcs) npcs.Add(name);
        foreach (var step in definition.Steps) if (step.TurnIn is not null) npcs.Add(step.TurnIn);
        foreach (var name in npcs)
        {
            RegisterNpcClickEvent(name, definition.Npcs[name], (_, _) => TalkAsync(), _ => Answers(name));
        }

        if (definition.KillIds.Count > 0) RegisterEvent(QuestEventKind.Kill, KillAsync, e => definition.KillIds.Contains(e.Id));
        if (definition.Steps.Any(s => s.Parts.Any(i => i.Kind == StepKind.Duel))) RegisterEvent(QuestEventKind.DuelEnd, DuelAsync, e => e.Other is not null);
        foreach (var step in definition.Steps)
        {
            foreach (var part in step.Parts.Where(p => p.Kind == StepKind.Deliver))
            {
                RegisterNpcGiveEvent(part.Npc!, definition.Npcs[part.Npc!], (_, item, _) => HandOverAsync(step, part, item),
                    (_, item, _) => State.Name == step.Id && item.ItemId == part.Item && State.GetFlag(part.Flag) < part.Count); // only the item the step still wants: the NPC's own work (refining) goes on for the others
            }

            foreach (var drop in step.Drops)
            {
                var stepName = step.Id;
                foreach (var monster in drop.Monsters) RegisterDrop(monster, drop.Item, drop.Percent, drop.Max, () => State.Name == stepName && !Finished(step));
            }
        }
    }

    private StepDef? Active => definition.StepNamed(State.Name);

    private bool BeginsHere => State.Name.Length == 0 && definition.Start.After.All(QuestDone);

    /// <summary>A daily quest between its rounds. A player saved as <c>done</c> by a version where it was not daily is read the same way (see <see cref="TalkAsync"/>)</summary>
    private bool Resting => definition.Start.Daily && State.Name is "rest" or "done";

    /// <summary>Whether the NPC <paramref name="name"/> has something to say to this player now: it begins the quest, or takes the step he is in</summary>
    private bool Answers(string name)
    {
        if (Resting) return definition.Start.Npcs.Contains(name);
        if (State.Name.Length != 0) return Active?.TurnIn == name;
        var start = definition.Start;
        // under the level the person says so (tooLow) or, with nothing to say, stays silent and lets the others answer
        return BeginsHere && start.Npcs.Contains(name) && (start.MaxLevel == 0 || Player.Player.Level <= start.MaxLevel)
            && (start.MinLevel == 0 || start.TooLow is not null || Player.Player.Level >= start.MinLevel);
    }

    protected override IReadOnlyList<QuestStep>? Steps
    {
        get
        {
            if (Active is not { } step) return null;
            List<QuestStep>? shown = null;
            foreach (var part in step.Parts)
            {
                if (part.Shows is not { } shows) continue;
                shown ??= new List<QuestStep>(step.Parts.Length);
                shown.Add(new QuestStep(shows.Kind, shows.Text, Done(part), shows.Total > 0 ? shows.Total : Total(part)));
            }

            return shown;
        }
    }

    /// <summary>Whether a kill of <paramref name="monster"/> counts for the kill part: it is asked for, or it is in the entry chosen by level (the flag <c>kind</c>)</summary>
    private bool Counts(StepDef part, uint monster) =>
        part.Levels.Length == 0 ? Array.IndexOf(part.Monsters, monster) >= 0 : part.Levels.FirstOrDefault(l => l.Monsters[0] == (uint)State.GetFlag("kind"))?.Monsters.Contains(monster) == true;

    private static bool Counts(StepDef part) => part.Kind is StepKind.Kill or StepKind.Deliver;

    private static int Total(StepDef part) => Counts(part) ? part.Count : 1;

    private int Done(StepDef part) => Counts(part) ? Math.Min(part.Count, State.GetFlag(part.Flag)) : State.GetFlag(part.Flag) != 0 ? 1 : 0;

    private bool Finished(StepDef step)
    {
        foreach (var part in step.Parts) if (Done(part) < Total(part)) return false;
        return true;
    }

    private Task KillAsync(QuestEventArgs e)
    {
        if (Active is not { } step) return Task.CompletedTask;
        foreach (var part in step.Parts)
        {
            if (part.Kind != StepKind.Kill || e.Called && !part.Called || !Counts(part, e.Id)) continue;
            if (State.GetFlag(part.Flag) < part.Count) State.AddFlag(part.Flag, 1);
        }

        return Task.CompletedTask;
    }

    private Task DuelAsync(QuestEventArgs e)
    {
        if (Active is not { } step) return Task.CompletedTask;
        foreach (var part in step.Parts)
        {
            if (part.Kind != StepKind.Duel || State.GetFlag(part.Flag) != 0) continue;
            if (e.Other!.Player.Level >= part.OpponentLevel && (!part.OtherAccount || e.Other.Player.AccountId != Player.Player.AccountId)) State.SetFlag(part.Flag, 1);
        }

        return Task.CompletedTask;
    }

    /// <summary>
    /// An item dragged onto the NPC. The client drags a stack with a count of 1, so what is taken is what the step still lacks from that stack, whatever count the
    /// packet carried. It is reserved in the counter before the first await, so two handovers at one instant cannot take more than the step asks, and given
    /// back if the take is refused. What was not needed stays in the bag
    /// </summary>
    private async Task HandOverAsync(StepDef step, StepDef part, ItemInstance item)
    {
        var take = Math.Min((int)item.Count, part.Count - State.GetFlag(part.Flag));
        if (take <= 0)
        {
            Done();
            return;
        }

        State.AddFlag(part.Flag, take);
        var taken = false;
        try
        {
            taken = await Player.TakeItemAsync(item, (byte)take);
        }
        finally
        {
            if (!taken) State.AddFlag(part.Flag, -take);
        }

        if (taken) await TurnInAsync(step);
        Done();
    }

    private async Task TalkAsync()
    {
        if (Resting)
        {
            // a player saved as done before the quest was daily is open again tomorrow: his day is today, saved at once
            if (State.Name == "done") State.TryTransition("done", "rest", ("day", (Player as PlayerEntity)?.QuestDay ?? 0));
            if (OpenAgain("day")) await BeginAsync();
            else Line(definition.Start.Rest!);
        }
        else if (State.Name.Length == 0) await BeginAsync();
        else if (Active is { } step) await TurnInAsync(step);
        Done();
    }

    private async Task BeginAsync()
    {
        var start = definition.Start;
        if (start.MinLevel > 0 && Player.Player.Level < start.MinLevel) // answered only with a text for it (Answers)
        {
            if (start.TooLow is not null) Line(start.TooLow);
            return;
        }

        var first = definition.Steps[0];
        var chosen = first.Parts.Select(p => p.Levels).FirstOrDefault(l => l.Length > 0);
        var level = chosen?.FirstOrDefault(l => l.Max == 0 || Player.Player.Level <= l.Max);
        // a repeat starts from nothing: the counters of the first step are put to 0 in the same change (what the last round left stays out)
        var flags = first.Parts.Where(Counts).Select(p => (p.Flag, 0)).Concat(level is null ? [] : [("kind", (int)level.Monsters[0])]).ToArray();
        if (!State.TryTransition(State.Name, first.Id, flags)) return;
        await SayPagesAsync(start.Pages, level is null ? [] : [Say(level.Text)]);
    }

    /// <summary>The pages one after the other, the player pressing Next between them</summary>
    private async Task SayPagesAsync(string[][] pages, params object[] args)
    {
        for (var i = 0; i < pages.Length; i++)
        {
            if (i > 0) await NextAsync();
            foreach (var key in pages[i]) Line(key, args);
        }
    }

    private async Task TurnInAsync(StepDef step)
    {
        var undone = false;
        foreach (var part in step.Parts)
        {
            if (Done(part) >= Total(part)) continue;
            undone = true;
            if (Counts(part)) { if (part.Left is not null) Line(part.Left, part.Count - State.GetFlag(part.Flag)); }
            else if (part.Missing is not null) Line(part.Missing);
        }

        if (undone) return;
        var index = Array.IndexOf(definition.Steps, step);
        var last = index + 1 >= definition.Steps.Length;
        var daily = definition.Start.Daily;
        var next = !last ? definition.Steps[index + 1].Id : daily ? "rest" : "done";
        var paid = await CompleteAsync(step.Id, next, last ? RewardOf(definition.Reward) : null, last && daily ? () => MarkToday("day") : null);
        if (paid == QuestRewardResult.Granted)
        {
            if (last && definition.Reward is { } done) await SayPagesAsync(done.Pages);
        }
        else if (paid != QuestRewardResult.WrongState && definition.Reward is { } fail) Line(paid == QuestRewardResult.NoSpace ? fail.Full : fail.Busy); // a second click after the paid reward says nothing
    }

    /// <summary>The reward of this player: the items for his class, and for his path where an item names one</summary>
    private QuestReward? RewardOf(RewardDef? reward)
    {
        if (reward is null) return null;
        var job = Player.Player.PlayerClass.GetClass();
        var path = Player.Player.SkillGroup;
        var items = new List<QuestRewardItem>(reward.Items.Length);
        foreach (var item in reward.Items)
        {
            if (item.Classes.Length > 0 && Array.IndexOf(item.Classes, ClassName(job)) < 0) continue;
            if (item.Paths.Length > 0 && Array.IndexOf(item.Paths, PathName(path)) < 0) continue;
            items.Add(new QuestRewardItem(item.Item, item.Count));
        }

        var experience = reward.PercentOfMissing > 0 && Player is PlayerEntity p ? (uint)(p.ExperienceMissing() * (ulong)reward.PercentOfMissing / 100) : reward.Experience;
        return new QuestReward(reward.Yang, experience, items);
    }

    private static string ClassName(EPlayerClass job) => job switch
    {
        EPlayerClass.NINJA => "ninja",
        EPlayerClass.SURA => "sura",
        EPlayerClass.SHAMAN => "shaman",
        _ => "warrior",
    };

    private static string PathName(ESkillGroup path) => path switch
    {
        ESkillGroup.BRANCH_A => "a",
        ESkillGroup.BRANCH_B => "b",
        _ => "none",
    };
}
