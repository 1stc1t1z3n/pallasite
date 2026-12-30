using Pallasite.Game.Content;

namespace Pallasite.Game.Quest.Scripts;

/// <summary>What only the whole script shows: steps nobody enters or leaves, people sent to and silent, events that are too long</summary>
internal sealed partial class ScriptCompiler
{
    /// <summary>The most things one event does on its longest way, everything it goes on to included. While it runs the same number is a fuse (<see cref="ScriptRun"/>)</summary>
    public const int MaxWay = 200;

    /// <summary>The steps one event may enter (<c>go</c>, then <c>on done</c>, then <c>go</c>...)</summary>
    public const int MaxEntered = 4;

    private static IEnumerable<Act> All(IEnumerable<Act> acts)
    {
        foreach (var act in acts)
        {
            yield return act;
            var inner = act switch
            {
                IfAct i => i.Then.Concat(i.Else),
                ChooseAct c => c.Options.SelectMany(o => o.Then),
                PayAct p => p.Otherwise ?? [],
                OpenPathAct o => o.Otherwise,
                SetPathAct s => s.Otherwise ?? [],
                InputAct i => i.Otherwise ?? [],
                ChooseSkillAct k => k.Otherwise ?? [],
                TrainSkillAct t => t.Otherwise ?? [],
                _ => [],
            };
            foreach (var a in All(inner)) yield return a;
        }
    }

    private static IEnumerable<Act> EventsOf(ScriptStep step) => All(step.Talks.Values.Concat(step.Hands.Select(h => h.Acts)).SelectMany(a => a).Concat(step.Done ?? []).Concat(step.PathChosen ?? []).Concat(step.Limit?.Then ?? []).Concat(step.Counted.Values.SelectMany(a => a)).Concat(step.Broken.Values.SelectMany(a => a)));

    private static IEnumerable<int> Goes(IEnumerable<Act> acts) => acts.Select(a => a switch { GoAct g => g.Step, PayAct p => p.Go, _ => -1 }).Where(s => s >= 0);

    private void Whole(ScriptDefinition s)
    {
        // what is saved under an old name moves to the new one: from a name that is still used it would be taken away, and a payment paid again
        foreach (var (at, name, ofStep) in _olds)
        {
            if (!ofStep && name is ("kind" or "day" or ScriptDefinition.RoundAt)) Fault(at, "bad_name", $"'{name}' is a name the server saves for itself, so it is not an old name.");
            var still = ofStep ? _stepAt.ContainsKey(name) ? "step" : null : _marks.ContainsKey(name) ? "payment" : _goals.ContainsKey(name) ? "goal" : _saved.ContainsKey(name) ? "variable" : null;
            if (still is not null) Fault(at, ContentCodes.DuplicateName, $"'{at.Text}' is still a {still} of this quest, so it is not an old name.");
        }

        foreach (var (at, step, person) in _talksOn)
        {
            if (!_steps[step].Talks.ContainsKey(person)) Fault(at, "no_talk", $"the step '{at.Text}' has no 'on talk {person}', so there is nothing to go on with.");
        }

        foreach (var step in _steps)
        {
            var at = _stepAt[step.Name];
            if (step.BackName is { } back && !step.Talks.ContainsKey(back)) Fault(at, "dead_end", $"the player is sent back to '{back}', but the step '{step.Name}' has no 'on talk {back}'.");
            foreach (var npc in step.Goals.Where(g => g.Kind == GoalKind.Talk).Select(g => _npcs.First(n => ReferenceEquals(n.Value, g.Npcs)).Key))
                if (!step.Talks.ContainsKey(npc)) Fault(at, "dead_end", $"the player is told to talk to '{npc}', but the step '{step.Name}' has no 'on talk {npc}'.");
            foreach (var npc in step.Goals.Where(g => g.Kind == GoalKind.Bring).Select(g => _npcs.First(n => ReferenceEquals(n.Value, g.Npcs)).Key).Distinct())
                if (!step.Talks.ContainsKey(npc)) Fault(at, "dead_end", $"things are brought to '{npc}', but the step '{step.Name}' has no 'on talk {npc}': that is also what he says when he takes them.");
        }

        foreach (var step in _steps)
        {
            var at = _stepAt[step.Name];
            foreach (var hand in step.Hands)
            {
                if (!step.Talks.ContainsKey(hand.Person)) Fault(at, "dead_end", $"things are handed to '{hand.Person}', but the step '{step.Name}' has no 'on talk {hand.Person}': who only talks to him hears nothing.");
                if (step.Goals.Exists(g => g.Kind == GoalKind.Bring && g.Item == hand.Item && g.Npcs.Intersect(_npcs[hand.Person]).Any())) Fault(at, ContentCodes.DuplicateName, $"the step '{step.Name}' has a 'bring' goal and an 'on hand' for the same item and '{hand.Person}': the goal takes it by itself. Write 'hand' in the goal, or take the event out.");
            }

            foreach (var goal in step.Goals.Where(g => g.Kind == GoalKind.Hand))
                if (!step.Hands.Exists(h => h.Item == goal.Item && ReferenceEquals(_npcs[h.Person], goal.Npcs))) Fault(at, "dead_end", $"the goal '{goal.Flag}' waits for something that is handed over, but the step '{step.Name}' has no 'on hand' for it.");
        }

        foreach (var (_, when) in _paidWhen)
            foreach (var (flag, _, _) in when) if (IsSaved(flag)) Fault(1, 1, ContentCodes.DuplicateName, $"'{flag}' stands after 'was paid when' and is still a name of this quest.");

        if (_failed) return; // what is below follows from the script being right

        foreach (var use in s.Uses)
            if (Way(use.Acts, "", 0, []) is var most and > MaxWay) Fault(1, 1, ContentCodes.OverLimit, $"'on use {use.Name}' does {most} things on its longest way; {MaxWay} is the most.");
        if (s.Steps.Length == 0) return; // only an 'on use'

        var first = s.Books.Length > 0 ? [.. s.Books.SelectMany(b => b.Steps)] : s.Hunts.Length > 0 ? [.. s.Hunts.SelectMany(h => h.Kinds.Select(k => k.Step))] : s.Accepted is null ? [0] : Goes(All(s.Accepted)).ToArray();
        var next = _steps.Select(x => Goes(EventsOf(x)).ToHashSet()).ToArray();
        var entered = new HashSet<int>(first);
        var open = new Queue<int>(first);
        while (open.TryDequeue(out var i)) foreach (var n in next[i]) if (entered.Add(n)) open.Enqueue(n);
        var ending = _steps.Where(x => EventsOf(x).Any(a => a is PayAct { Finishes: true } or GoAct { Step: GoAct.Beginning })).Select(x => x.Index).ToHashSet();
        for (var grew = true; grew;)
        {
            grew = false;
            foreach (var step in _steps) if (!ending.Contains(step.Index) && next[step.Index].Overlaps(ending)) grew |= ending.Add(step.Index);
        }

        foreach (var step in _steps)
        {
            var at = _stepAt[step.Name];
            if (!entered.Contains(step.Index)) Fault(at, "never_reached", $"no player ever enters the step '{step.Name}'. Add a 'go {step.Name}' where he should.");
            else if (!ending.Contains(step.Index))
                Fault(at, "dead_end", next[step.Index].Count == 0 ? $"a player who enters the step '{step.Name}' can never leave it. Add a 'go' or a 'finish'." : $"from the step '{step.Name}' the quest can never end. Some way must lead to a 'finish'.");
        }

        foreach (var pay in _pays.Where(p => p.Bonuses.Length > 0))
        {
            if (s.Rounds || s.Repeats) Fault(pay.Line, 1, "lasting_bonus", $"a lasting bonus is given once, so its quest is done once: take {(s.EachTime ? "'each time'" : "'daily' or 'repeats'")} out of 'start'.");
            else if (_pays.Exists(p => p != pay && p.Mark == pay.Mark)) Fault(pay.Line, 1, "lasting_bonus", $"this payment is made in two ways, both saved as '{pay.Mark}': the server could not tell which bonus he has. Give each a name of its own.");
        }

        foreach (var step in s.Grace is null ? _steps : [])
        {
            foreach (var drop in step.Drops)
            {
                if (drop.During is null || step.Drops.Exists(d => d.Item == drop.Item && d.During is null) || !step.Goals.Exists(g => g.Kind is GoalKind.Bring or GoalKind.Hand && g.Item == drop.Item)) continue;
                Fault(_stepAt[step.Name], "dead_end", $"what the step '{step.Name}' asks for falls only during a period: who lacks some at its end stays in the step until the next one. Write 'during ... and 3 days after' in 'start' and he is out of it then.", warning: true);
                break;
            }
        }

        if (s.Repeats)
        {
            foreach (var pay in _steps.SelectMany(EventsOf).OfType<PayAct>())
            {
                var why = pay.Mark is not null ? "'pay' pays once ever, and this quest 'repeats'. Pay in 'finish', or take 'repeats' out of 'start'."
                    : s.BeginsByUse ? null // the item is what each round costs; where it may come from is for the check of the realm
                    : pay.Reward.Yang > 0 || pay.Reward.Experience > 0 || pay.Reward.PercentOfMissing > 0 || pay.Reward.PercentOfLevel > 0 ? "a quest that 'repeats' gives no yang and no experience: he could do it all day long. Make it 'daily', or take the prize out."
                    : (pay.Reward.Items.Length > 0 || pay.Horse > 0 || pay.NextHorse || pay.Adds.Length > 0 || pay.Boosts.Length > 0) && pay.Takes.Length == 0 && pay.Cost == 0 ? "a quest that 'repeats' gives something only for something: write what he hands over, 'take 1 ...', in the same 'finish'."
                    : null;
                if (why is not null) Fault(pay.Line, 1, "repeats_prize", why);
            }
        }

        var ways = new Dictionary<(int, string, int), int>();
        foreach (var step in _steps)
        {
            foreach (var (person, _) in step.Talks) TooFar(Way(step.Index, person, 0, ways), step, $"on talk {person}");
            foreach (var hand in step.Hands) TooFar(Way(hand.Acts, hand.Person, 0, ways), step, $"on hand to {hand.Person}");
            if (step.Done is not null) TooFar(Way(step.Index, "", 0, ways), step, "on done");
            foreach (var (goal, said) in step.Counted) TooFar(Way(said, null, 0, ways), step, $"on counted {goal}");
            foreach (var (what, acts) in step.Broken) TooFar(Way(acts, null, 0, ways), step, $"on {what}");
            if (step.Limit is { } limit) TooFar(Way(limit.Then, null, 0, ways), step, "limit");
            if (step.PathChosen is { } path) TooFar(Way(path, null, 0, ways), step, "on path chosen");
        }

        var flags = (s.Hunts.Length > 0 ? 2 : s.Books.Length > 0 ? 1 + ScriptBook.Counts.Length : 0) + _saved.Count + _goals.Count + _marks.Count + (s.Rounds ? 1 : 0) + (_byLevel.Count == 0 ? 0 : 1); // the day it was done or the moment he accepted, the monsters of the round
        if (flags > API.Core.Models.QuestState.MaxFlagsPerQuest) Fault(1, 1, ContentCodes.OverLimit, $"the quest saves {flags} names; {API.Core.Models.QuestState.MaxFlagsPerQuest} is the most.");
    }

    private void TooFar(int way, ScriptStep step, string what)
    {
        if (way > MaxWay) Fault(_stepAt[step.Name], ContentCodes.OverLimit, $"'{what}' of the step '{step.Name}' does {way} things on its longest way; {MaxWay} is the most.");
    }

    /// <summary>The longest way through the event of a person ("" is <c>on done</c>) of a step, with the steps it goes on to</summary>
    private int Way(int step, string person, int entered, Dictionary<(int, string, int), int> known)
    {
        if (step < 0 || entered > MaxEntered) return 0;
        if (known.TryGetValue((step, person, entered), out var way)) return way;
        var acts = person.Length == 0 ? _steps[step].Done : _steps[step].Talks.GetValueOrDefault(person);
        return known[(step, person, entered)] = acts is null ? 0 : Way(acts, person.Length == 0 ? null : person, entered, known);
    }

    private int Way(Act[] acts, string? person, int entered, Dictionary<(int, string, int), int> known)
    {
        var sum = 0;
        foreach (var act in acts)
        {
            sum += 1 + act switch
            {
                IfAct i => Math.Max(Way(i.Then, person, entered, known), Way(i.Else, person, entered, known)),
                ChooseAct c => c.Options.Length == 0 ? 0 : c.Options.Max(o => Way(o.Then, person, entered, known)),
                OpenPathAct o => Way(o.Otherwise, person, entered, known),
                SetPathAct s => Way(s.Otherwise ?? [], person, entered, known),
                InputAct i => Way(i.Otherwise ?? [], person, entered, known),
                ChooseSkillAct k => Way(k.Otherwise ?? [], person, entered, known),
                TrainSkillAct t => Way(t.Otherwise ?? [], person, entered, known),
                PayAct p => p.Sets.Length + Math.Max(Way(p.Otherwise ?? [], person, entered, known), p.Go < 0 ? 0 : (p.Talks && person is not null ? Way(p.Go, person, entered + 1, known) : 0) + Way(p.Go, "", entered + 1, known)),
                GoAct g => (g.Talk && person is not null ? Way(g.Step, person, entered + 1, known) : 0) + Way(g.Step, "", entered + 1, known),
                _ => 0,
            };
        }

        return sum;
    }
}
