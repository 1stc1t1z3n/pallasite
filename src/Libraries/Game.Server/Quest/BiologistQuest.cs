using Microsoft.Extensions.DependencyInjection;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.World;
using Pallasite.Game.Biologist;
using Pallasite.Game.Persistence;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.Quest;

/// <summary>
/// The Biologist (docs/design/biologist.md): long steps from the operator's <c>biologist.json</c>. One piece at a time is handed to him by dragging it onto
/// him; he keeps it, rolls the chance and sets the wait, in one write unit. After the last piece the stone of the second part; the stone gives the lasting
/// bonus and the box, in one unit too. No row of its own: the quest's state (<c>open</c>, <c>done</c>) and flags (<see cref="BiologistRules"/>) are all
/// there is, and the lasting bonuses are worked out from them at every login and every equipment change (<c>PlayerEntity.AddLastingBonuses</c>).
/// </summary>
[Quest("biologist")]
internal sealed class BiologistQuest(QuestState state, IPlayerEntity player) : Quest(state, player)
{
    /// <summary>Tests that build the quest by hand put their service here</summary>
    internal BiologistService? Source { get; set; }

    private BiologistService Service => Source ?? ((PlayerEntity)Player).Services.GetRequiredService<BiologistService>();

    private BiologistFile File => Service.File;

    public override void Init()
    {
        if (Player is not PlayerEntity p || (Source ?? p.Services.GetService<BiologistService>()) is not { File: { Steps.Count: > 0 } file }) return;
        RegisterNpcClickEvent(Say(Texts.Biologist.Name), file.Npc, TalkAsync);
        var known = file.Steps.SelectMany(s => new[] { s.Piece, s.Stone }).Append(file.Elixir).Where(i => i != 0).ToHashSet(); // what he takes: pieces, stones, the elixir
        RegisterNpcGiveEvent(Say(Texts.Biologist.Name), file.Npc, GiveAsync, (_, item, _) => known.Contains(item.ItemId));
        for (var i = 0; i < file.Steps.Count; i++)
        {
            var (number, step) = (i + 1, file.Steps[i]);
            foreach (var monster in step.From)
            {
                RegisterDrop(monster, step.Piece, step.DropPercent, step.Count, () => IsOpen(number, part: 0, step.Level));
            }

            foreach (var monster in step.StoneFrom)
            {
                RegisterDrop(monster, step.Stone, step.StonePercent, 1, () => IsOpen(number, part: 1, step.Level));
            }
        }
    }

    private bool IsOpen(int number, int part, int level) =>
        State.Name == BiologistRules.Open && State.GetFlag(BiologistRules.StepFlag) == number && State.GetFlag(BiologistRules.PartFlag) == part &&
        Player is PlayerEntity p && p.GetPoint(EPoint.LEVEL) >= level;

    /// <summary>
    /// The quest panel: the open step's ask with how many are accepted, and while the wait runs, the hours left (rounded up, changed at each hour: the line is
    /// a list of texts, not a clock). The texts are <c>content/quests/biologist.json</c>
    /// </summary>
    protected override IReadOnlyList<QuestStep>? Steps
    {
        get
        {
            if (State.Name != BiologistRules.Open || Player is not PlayerEntity p || File.Steps.Count == 0) return null;
            var step = OpenStep;
            if (p.GetPoint(EPoint.LEVEL) < step.Level) return [new(QuestStepKind.None, "level.step", 0, 1, step.Level)];
            if (State.GetFlag(BiologistRules.PartFlag) == 1) return [new(QuestStepKind.Item, "piece.step", 0, 1, NameOf(step.Stone))];
            var asked = new QuestStep(QuestStepKind.Item, "piece.step", Math.Min(State.GetFlag(BiologistRules.GotFlag), step.Count), step.Count, NameOf(step.Piece));
            var left = State.GetFlag(BiologistRules.WaitFlag) - Now;
            if (left <= 0) return [asked];
            return [asked, left > 3600 ? new(QuestStepKind.None, "wait.step", 0, 1, (left + 3599) / 3600) : new(QuestStepKind.None, "wait_soon.step", 0, 1)];
        }
    }

    /// <summary>Adds the lasting bonuses of the done steps to the sums of the equipment (a recalculation of the equipment bonuses)</summary>
    internal void AddBonuses(int[] sums)
    {
        if (File.Steps.Count == 0) return;
        foreach (var bonus in BiologistRules.Bonuses(File, State.Name, f => State.GetFlag(f))) sums[(byte)bonus.Type] += bonus.Value;
    }

    private string NameOf(uint item) => ((PlayerEntity)Player).ItemManager.GetItem(item) is { } proto ? (proto.TranslatedName.Length > 0 ? proto.TranslatedName : proto.Name.Length > 0 ? proto.Name : "?") : "?";

    private BiologistStep OpenStep => File.Steps[Math.Clamp(State.GetFlag(BiologistRules.StepFlag), 1, File.Steps.Count) - 1];

    private int Now => BiologistRules.Seconds(((PlayerEntity)Player).UtcNow);

    private int Level => (int)((PlayerEntity)Player).GetPoint(EPoint.LEVEL);

    // ---- the talk

    private async Task TalkAsync(IPlayerEntity player, uint vid)
    {
        if (player is not PlayerEntity p || p.Map?.GetEntity(vid) is not { } npc || !p.IsNear(npc)) return;
        var language = p.Language;
        if (State.Name == BiologistRules.Done)
        {
            Text(Texts.Biologist.AllDone);
            Done();
            return;
        }

        if (State.Name == BiologistRules.Open)
        {
            var step = OpenStep;
            var number = State.GetFlag(BiologistRules.StepFlag);
            if (Level < step.Level)
            {
                Text(Texts.Biologist.NeedLevel.Format(language, step.Level));
                Done();
                return;
            }

            Text(Texts.Biologist.Status.Format(language, [number, StepAsked(step), State.GetFlag(BiologistRules.GotFlag), step.Count]));
            if (State.GetFlag(BiologistRules.PartFlag) == 1) Text(Texts.Biologist.StatusStone.Format(language, NameOf(step.Stone)));
            else
            {
                var left = State.GetFlag(BiologistRules.WaitFlag) - Now;
                if (left > 0)
                {
                    var (h, m) = BiologistRules.Left(left);
                    Text(Texts.Biologist.StatusWait.Format(language, h, m));
                }
                else
                {
                    Text(Texts.Biologist.StatusReady);
                }

                if (State.GetFlag(BiologistRules.BoostFlag) == 1) Text(Texts.Biologist.StatusBoost);
            }

            Done();
            return;
        }

        var first = File.Steps[0];
        if (Level < first.Level)
        {
            Text(Texts.Biologist.NeedLevel.Format(language, first.Level));
            Done();
            return;
        }

        Text(Texts.Biologist.Offer.Format(language, 1, first.Count, NameOf(first.Piece)));
        var choice = await ChoiceAsync(false, Say(Texts.Biologist.Accept), Say(Texts.Biologist.NotNow));
        Done(true);
        if (choice != 0 || State.Name.Length != 0 || p.Map?.GetEntity(vid) is not { } still || !p.IsNear(still) || Level < first.Level) return;
        if (State.TryTransition("", BiologistRules.Open, (BiologistRules.StepFlag, 1)))
        {
            p.SendText(Texts.Biologist.Started, [1, first.Count, NameOf(first.Piece)]);
        }
    }

    private string StepAsked(BiologistStep step) => $"{step.Count} x {NameOf(step.Piece)}";

    // ---- the hand-in

    internal async Task GiveAsync(IPlayerEntity player, ItemInstance item, byte count)
    {
        if (player is not PlayerEntity p || File.Steps.Count == 0) return;
        if (State.Name != BiologistRules.Open)
        {
            p.SendText(State.Name == BiologistRules.Done ? Texts.Biologist.AllDone : Texts.Biologist.NothingAsked);
            return;
        }

        var step = OpenStep;
        if (Level < step.Level)
        {
            p.SendText(Texts.Biologist.NeedLevel, [step.Level]);
            return;
        }

        if (item.ItemId == File.Elixir && File.Elixir != 0) await ElixirAsync(p, item);
        else if (item.ItemId == step.Piece) await PieceAsync(p, item, step);
        else if (step.Stone != 0 && item.ItemId == step.Stone) await StoneAsync(p, item, step);
        else p.SendText(Texts.Biologist.NotThis, [State.GetFlag(BiologistRules.PartFlag) == 1 ? NameOf(step.Stone) : StepAsked(step)]);
    }

    private async Task ElixirAsync(PlayerEntity p, ItemInstance item)
    {
        if (State.GetFlag(BiologistRules.PartFlag) == 1)
        {
            p.SendText(Texts.Biologist.ElixirNoPieces);
            return;
        }

        if (State.GetFlag(BiologistRules.BoostFlag) == 1)
        {
            p.SendText(Texts.Biologist.ElixirAlready);
            return;
        }

        var left = State.GetFlag(BiologistRules.WaitFlag) - Now;
        if (left > 0)
        {
            var (h, m) = BiologistRules.Left(left);
            p.SendText(Texts.Biologist.ElixirNotYet, [h, m]);
            return;
        }

        using var move = MoveScope.Begin(MoveReason.Quest);
        var saved = Snapshot();
        var granted = await p.GrantAsync(new PlayerEntity.Grant([], Spend: item, InUnit: () => State.SetFlag(BiologistRules.BoostFlag, 1), Undo: Restore(saved)));
        p.SendText(granted.Done ? Texts.Biologist.ElixirDrunk : Texts.Biologist.Busy);
    }

    /// <summary>One piece: it leaves, the roll is made and the wait is set in one write unit; a unit the database refuses puts the saved flags back (Grant.Undo) and the piece stays</summary>
    private async Task PieceAsync(PlayerEntity p, ItemInstance item, BiologistStep step)
    {
        if (State.GetFlag(BiologistRules.PartFlag) == 1)
        {
            p.SendText(Texts.Biologist.PiecesDone, [NameOf(step.Stone)]);
            return;
        }

        var now = Now;
        var left = State.GetFlag(BiologistRules.WaitFlag) - now;
        if (left > 0)
        {
            var (h, m) = BiologistRules.Left(left);
            p.SendText(Texts.Biologist.TooEarly, [h, m]);
            return;
        }

        var number = State.GetFlag(BiologistRules.StepFlag);
        var accepted = BiologistRules.Accepted(Service.Between(1, 101), BiologistRules.Percent(File, State.GetFlag(BiologistRules.BoostFlag) == 1));
        var got = State.GetFlag(BiologistRules.GotFlag) + (accepted ? 1 : 0);
        var complete = got >= step.Count;
        var finishes = complete && step.Stone == 0;
        var next = now + BiologistRules.WaitSeconds(File, step);
        var items = finishes && step.Box != 0 ? new[] { p.ItemManager.CreateItem(p.ItemManager.GetItem(step.Box)!, 1) } : [];
        var saved = Snapshot();
        using var move = MoveScope.Begin(MoveReason.Quest);
        var granted = await p.GrantAsync(new PlayerEntity.Grant(items, Spend: item, InUnit: () =>
        {
            if (finishes)
            {
                Advance(number, 0);
                return;
            }

            State.SetFlag(BiologistRules.GotFlag, got);
            State.SetFlag(BiologistRules.WaitFlag, complete ? 0 : next);
            State.SetFlag(BiologistRules.BoostFlag, 0);
            if (complete) State.SetFlag(BiologistRules.PartFlag, 1);
        }, Undo: Restore(saved)));
        if (!granted.Done)
        {
            p.SendText(granted.Outcome == PlayerEntity.GrantOutcome.NoSpace ? Texts.Biologist.NoRoom : Texts.Biologist.Busy);
            return;
        }

        var (hours, minutes) = BiologistRules.Left(next - now);
        if (finishes) Finished(p, number, 0);
        else if (complete) p.SendText(Texts.Biologist.AcceptedLast, [step.Count, NameOf(step.Stone)]);
        else p.SendText(accepted ? Texts.Biologist.Accepted : Texts.Biologist.Spoiled, [got, step.Count, hours, minutes]);
    }

    /// <summary>The stone: the lasting bonus (one of the options when the step has them, asked first) and the box, in one write unit</summary>
    private async Task StoneAsync(PlayerEntity p, ItemInstance item, BiologistStep step)
    {
        if (State.GetFlag(BiologistRules.PartFlag) == 0)
        {
            p.SendText(Texts.Biologist.PiecesFirst, [State.GetFlag(BiologistRules.GotFlag), step.Count]);
            return;
        }

        var number = State.GetFlag(BiologistRules.StepFlag);
        var pick = 0;
        if (step.Choices.Count > 0)
        {
            Text(Texts.Biologist.PickBonus);
            var labels = step.Choices.Select(c => c.Label ?? BonusText(c.Bonuses)).Concat([Say(Texts.Biologist.NotNow)]).ToArray();
            var answer = await ChoiceAsync(false, labels);
            Done(true);
            if (answer >= step.Choices.Count)
            {
                p.SendText(Texts.Biologist.Cancelled);
                return;
            }

            // the answer took time: what was asked is asked again
            if (State.Name != BiologistRules.Open || State.GetFlag(BiologistRules.StepFlag) != number || State.GetFlag(BiologistRules.PartFlag) != 1) return;
            pick = answer + 1;
        }

        var items = step.Box != 0 ? new[] { p.ItemManager.CreateItem(p.ItemManager.GetItem(step.Box)!, 1) } : [];
        using var move = MoveScope.Begin(MoveReason.Quest);
        var saved = Snapshot();
        var granted = await p.GrantAsync(new PlayerEntity.Grant(items, Spend: item, InUnit: () => Advance(number, pick), Undo: Restore(saved)));
        if (!granted.Done)
        {
            p.SendText(granted.Outcome == PlayerEntity.GrantOutcome.NoSpace ? Texts.Biologist.NoRoom : Texts.Biologist.Busy);
            return;
        }

        Finished(p, number, pick);
    }

    /// <summary>The state name and the values of the flags a hand-in may change: what <see cref="Restore"/> puts back when the unit is known not to be written</summary>
    private (string Name, (string Flag, int Value)[] Flags) Snapshot()
    {
        var number = State.GetFlag(BiologistRules.StepFlag);
        string[] names = [BiologistRules.StepFlag, BiologistRules.GotFlag, BiologistRules.WaitFlag, BiologistRules.PartFlag, BiologistRules.BoostFlag, BiologistRules.ChoiceFlag(number)];
        return (State.Name, [.. names.Select(n => (n, State.GetFlag(n)))]);
    }

    private Action Restore((string Name, (string Flag, int Value)[] Flags) saved) => () =>
    {
        State.SetName(saved.Name);
        foreach (var (flag, value) in saved.Flags) State.SetFlag(flag, value);
        ((PlayerEntity)Player).RefreshLastingBonuses(); // an equipment change during the write must not keep a bonus that was not written
    };

    /// <summary>The step is done: the flags of it are cleared, the pick is kept, and the next step opens or the quest is done (in the unit)</summary>
    private void Advance(int number, int pick)
    {
        State.SetFlag(BiologistRules.GotFlag, 0);
        State.SetFlag(BiologistRules.WaitFlag, 0);
        State.SetFlag(BiologistRules.PartFlag, 0);
        State.SetFlag(BiologistRules.BoostFlag, 0);
        if (pick > 0) State.SetFlag(BiologistRules.ChoiceFlag(number), pick);
        if (number >= File.Steps.Count) State.SetName(BiologistRules.Done);
        State.SetFlag(BiologistRules.StepFlag, number + 1);
    }

    private void Finished(PlayerEntity p, int number, int pick)
    {
        var step = File.Steps[number - 1];
        var gained = step.Bonus.Count > 0 ? step.Bonus : pick > 0 ? step.Choices[pick - 1].Bonuses : [];
        p.RefreshLastingBonuses();
        var said = pick > 0 && step.Choices[pick - 1].Label is { } label ? label : BonusText(gained);
        p.SendText(gained.Count > 0 ? Texts.Biologist.StepDone : Texts.Biologist.StepDoneNoBonus, gained.Count > 0 ? [number, said] : [number]);
        if (number < File.Steps.Count) p.SendText(Texts.Biologist.NextStep);
    }

    private static string BonusText(List<BonusDef> bonuses) => string.Join(", ", bonuses.Select(b => $"{b.Apply} {(b.Value > 0 ? "+" : "")}{b.Value}"));
}
