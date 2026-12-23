using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.World;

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
            RegisterNpcClickEvent(name, definition.Npcs[name], (_, _) => TalkAsync(name), _ => Answers(name));
        }

        if (definition.KillIds.Count > 0) RegisterEvent(QuestEventKind.Kill, KillAsync, e => definition.KillIds.Contains(e.Id));
        if (definition.Steps.Any(s => s.Steps.Any(i => i.Kind == StepKind.Duel))) RegisterEvent(QuestEventKind.DuelEnd, DuelAsync, e => e.Other is not null);
    }

    private StepDef? Active => definition.StepNamed(State.Name);

    private bool BeginsHere => State.Name.Length == 0 && definition.Start.After.All(QuestDone);

    /// <summary>Whether the NPC <paramref name="name"/> has something to say to this player now: it begins the quest, or takes the step he is in</summary>
    private bool Answers(string name) =>
        State.Name.Length == 0 ? BeginsHere && definition.Start.Npcs.Contains(name) : Active?.TurnIn == name;

    protected override IReadOnlyList<QuestStep>? Steps
    {
        get
        {
            if (Active is not { Steps.Length: > 0 } step) return null;
            var shown = new List<QuestStep>(step.Steps.Length);
            foreach (var inner in step.Steps)
            {
                if (inner.Shows is not { } shows) continue;
                var total = inner.Kind == StepKind.Kill ? inner.Count : 1;
                shown.Add(new QuestStep(shows.Kind, shows.Text, Done(inner), shows.Total > 0 ? shows.Total : total));
            }

            return shown;
        }
    }

    private int Done(StepDef step) => step.Kind == StepKind.Kill ? Math.Min(step.Count, State.GetFlag(step.Flag)) : State.GetFlag(step.Flag) != 0 ? 1 : 0;

    private Task KillAsync(QuestEventArgs e)
    {
        if (Active is not { } step) return Task.CompletedTask;
        foreach (var inner in step.Steps)
        {
            if (inner.Kind != StepKind.Kill || e.Called && !inner.Called || Array.IndexOf(inner.Monsters, e.Id) < 0) continue;
            if (State.GetFlag(inner.Flag) < inner.Count) State.AddFlag(inner.Flag, 1);
        }

        return Task.CompletedTask;
    }

    private Task DuelAsync(QuestEventArgs e)
    {
        if (Active is not { } step) return Task.CompletedTask;
        foreach (var inner in step.Steps)
        {
            if (inner.Kind != StepKind.Duel || State.GetFlag(inner.Flag) != 0) continue;
            if (e.Other!.Player.Level >= inner.OpponentLevel && (!inner.OtherAccount || e.Other.Player.AccountId != Player.Player.AccountId)) State.SetFlag(inner.Flag, 1);
        }

        return Task.CompletedTask;
    }

    private async Task TalkAsync(string npc)
    {
        if (State.Name.Length == 0) await BeginAsync();
        else if (Active is { } step) await TurnInAsync(step);
        Done();
    }

    private async Task BeginAsync()
    {
        var start = definition.Start;
        if (start.MinLevel > 0 && Player.Player.Level < start.MinLevel) // the NPC answers as soon as the earlier quest is done: under the level, it says so and nothing starts
        {
            if (start.TooLow is not null) Line(start.TooLow);
            return;
        }

        if (!State.TryTransition("", definition.Steps[0].Id)) return;
        await SayPagesAsync(start.Pages);
    }

    /// <summary>The pages one after the other, the player pressing Next between them</summary>
    private async Task SayPagesAsync(string[][] pages)
    {
        for (var i = 0; i < pages.Length; i++)
        {
            if (i > 0) await NextAsync();
            foreach (var key in pages[i]) Line(key);
        }
    }

    private async Task TurnInAsync(StepDef step)
    {
        var undone = false;
        foreach (var inner in step.Steps)
        {
            if (Done(inner) >= (inner.Kind == StepKind.Kill ? inner.Count : 1)) continue;
            undone = true;
            if (inner.Kind == StepKind.Kill) { if (inner.Left is not null) Line(inner.Left, inner.Count - State.GetFlag(inner.Flag)); }
            else if (inner.Missing is not null) Line(inner.Missing);
        }

        if (undone) return;
        var index = Array.IndexOf(definition.Steps, step);
        var next = index + 1 < definition.Steps.Length ? definition.Steps[index + 1].Id : "done";
        var reward = definition.Reward is { } r && next == "done"
            ? new QuestReward(r.Yang, r.Experience, [.. r.Items.Select(i => new QuestRewardItem(i.Item, i.Count))])
            : null;
        var paid = await CompleteAsync(step.Id, next, reward);
        if (paid == QuestRewardResult.Granted)
        {
            if (definition.Reward is { } done && next == "done") await SayPagesAsync(done.Pages);
        }
        else if (definition.Reward is { } fail) Line(paid == QuestRewardResult.NoSpace ? fail.Full : fail.Busy);
    }
}
