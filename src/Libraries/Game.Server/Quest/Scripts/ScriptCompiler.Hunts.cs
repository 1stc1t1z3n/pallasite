using Pallasite.Game.Content;

namespace Pallasite.Game.Quest.Scripts;

/// <summary><c>hunt 7: kill 10 boar or 5 wolf { yang 100 }</c>: a row of hunts in one quest, so that one line in the file is one hunt and the player has one of them at a time</summary>
internal sealed partial class ScriptCompiler
{
    internal static readonly string[] HuntWords = ["experience", "yang", "item", "horse", "add", "notice"];

    private readonly List<ScriptHunt> _hunts = [];

    /// <summary>Each kind he may choose is a step of its own with one goal: the choice is the step he is saved in. Its name has the monster's, so the two may change places in the file</summary>
    private void Hunt(Node node, bool last)
    {
        var w = new Words(node.Head);
        w.Need("hunt");
        var level = w.Number("the level of the hunt", 1, 250);
        var at = w.Last;
        if (_hunts.Count > 0 && level <= _hunts[^1].Level) throw new ScriptFault(at, ContentCodes.BadValue, $"the levels must rise: 'hunt {level}' comes after 'hunt {_hunts[^1].Level}'.");
        w.Need(":");
        w.Need("kill");
        var kinds = new List<(ScriptText Answer, ScriptStep Step)>();
        do
        {
            var count = w.Number("how many", 1, 10_000);
            var monster = w.Next("the name of the monster");
            var numbers = Known(_monsters, monster, "monster");
            if (_byLevel.ContainsKey(monster.Text)) throw new ScriptFault(monster, ContentCodes.BadValue, $"'{monster.Text}' is another monster for each level, and a hunt has its level: name the monster itself.");
            var name = $"hunt_{level}_{monster.Text}";
            if (name.Length > 32) throw new ScriptFault(monster, "bad_name", $"'{monster.Text}' is too long a name for this hunt, which is saved as '{name}': 32 letters is the most.");
            if (kinds.Exists(k => k.Step.Name == name)) throw new ScriptFault(monster, ContentCodes.DuplicateName, $"'{monster.Text}' is there twice.");
            var answer = Called(w, monster, numbers, count, name);
            var step = new ScriptStep { Name = name, Index = _steps.Count + kinds.Count };
            step.Goals.Add(new ScriptGoal(GoalKind.Kill, ScriptHunt.Killed, count, numbers, [], $"{name}.step"));
            kinds.Add((answer, step));
        }
        while (w.Take("or"));
        w.End();
        if (kinds.Count > 2) throw new ScriptFault(at, ContentCodes.OverLimit, "he chooses between two kinds of monster at most.");
        foreach (var line in Block(node))
            if (!HuntWords.Contains(line.Head[0].Text)) throw Unknown(line.Head[0], HuntWords, $"'{line.Head[0].Text}' cannot stand in a hunt. It holds only its prize: {string.Join(", ", HuntWords.Select(x => $"'{x}'"))}.");

        // the prize is a 'finish' that says which hunt was paid, in the same write
        var pay = Paid(at with { Kind = TokenKind.Word, Text = "finish" }, null, node, new Context(kinds[0].Step));
        var whole = pay with { GoesOn = !last, Sets = [.. pay.Sets, new SetAct(at.Line, ScriptHunt.PaidLevel, level, false, 0, 250), new SetAct(at.Line, ScriptHunt.Killed, 0, false, 0, 0)] };
        _pays[_pays.IndexOf(pay)] = whole;
        foreach (var (_, step) in kinds)
        {
            step.Done = [whole];
            _stepAt[step.Name] = at;
            _places[$"/steps/{step.Index}"] = ScriptReader.Place(at.Line, at.Column);
            _steps.Add(step);
        }

        _hunts.Add(new ScriptHunt(level, [.. kinds.Select(k => (k.Answer, k.Step.Index))], whole));
        if (_length.TryGetValue("title", out var title) && Math.Max(title.Pt, title.En) + $" {level}".Length > QuestTexts.TitleMax)
            Fault(_keyAt["title"], "text_too_long", $"the level of the hunt stands after the title ('... {level}'), and a title has room for {QuestTexts.TitleMax} letters with it.");
    }

    /// <summary>The line of the panel, and the answer with the number before it: the words of the script, or the game's name of the monster</summary>
    private ScriptText Called(Words w, Token monster, uint[] numbers, int count, string step)
    {
        var (panel, option) = ($"{step}.step", $"{step}.option");
        if (w.Peek?.Kind == TokenKind.Text)
        {
            var pt = w.Next("the name");
            w.Need("|");
            var en = w.Of(TokenKind.Text, "the English text");
            if (Pair(pt, en, panel, TextUse.Step).Args.Length > 0) throw new ScriptFault(pt, ContentCodes.BadValue, "write what the monsters are called, with no variable.");
            return Pair(pt with { Text = $"{count} {pt.Text}" }, en with { Text = $"{count} {en.Text}" }, option, TextUse.Option);
        }

        if (numbers.Length > 1) throw new ScriptFault(monster, ContentCodes.MissingField, $"'{monster.Text}' is several monsters: write after it what they are called, \"Lobos\" | \"Wolves\".");
        var mark = $"{{monster:{numbers[0]}}}";
        const int name = 24; // the letters a name of the game counts for (Shown)
        (_texts[panel], _length[panel]) = (new TextPair(mark, mark), (name, name));
        (_texts[option], _length[option]) = (new TextPair($"{count} {mark}", $"{count} {mark}"), ($"{count} ".Length + name, $"{count} ".Length + name));
        return new ScriptText(option, []);
    }
}
