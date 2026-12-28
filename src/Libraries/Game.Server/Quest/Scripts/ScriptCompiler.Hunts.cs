using Pallasite.Game.Content;
using Pallasite.Game.Quest.Files;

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

    // ---- the hunts that an item gives

    internal static readonly string[] BookWords = ["kill", "finish"], PickWords = ["experience", "yang", "item"];

    private readonly List<ScriptBook> _books = [];

    /// <summary><c>hunts easy alone { kill 35 wolf and 5 boar ... finish { } }</c>: each line is a step of its own. It is saved by its first monster and not by its place, so lines may be added and moved</summary>
    private void Book(Node node)
    {
        var w = new Words(node.Head);
        w.Need("hunts");
        var name = w.Next("the name of the item that gives them");
        var item = OneItemOf(name, "used");
        var alone = w.Take("alone");
        w.End();
        if (_books.Exists(b => b.Item == item)) throw new ScriptFault(name, ContentCodes.DuplicateName, $"there is a 'hunts {name.Text}' already.");
        Node? finish = null;
        var steps = new List<ScriptStep>();
        var faulty = false;
        foreach (var line in Block(node))
        {
            faulty |= !Try(() =>
            {
                var first = line.Head[0];
                if (first.Is("kill")) steps.Add(HuntOf(line, name, alone, _steps.Count + steps.Count, steps));
                else if (!first.Is("finish")) throw Unknown(first, BookWords, $"'{first.Text}' cannot stand in 'hunts'. It holds a hunt on each line, 'kill 35 wolf', and one 'finish' that pays any of them.");
                else if (finish is not null) throw new ScriptFault(first, ContentCodes.DuplicateName, "'finish' is there twice: one pays any hunt of the list.");
                else if (line.Head.Count > 1) throw new ScriptFault(line.Head[1], "syntax", "this 'finish' has no name.");
                else if (line.Next is { } next) throw new ScriptFault(next.Head[0], "syntax", $"'{next.Head[0].Text}' does not belong here: a prize that he has no room for waits for him.");
                else finish = line;
            });
        }

        if (faulty) return;
        if (steps.Count == 0) throw new ScriptFault(name, ContentCodes.MissingField, "the list has no hunt: write one on a line, kill 35 wolf.");
        if (finish is null) throw new ScriptFault(name, ContentCodes.MissingField, "the list has no 'finish', which says what each of its hunts pays.");
        foreach (var line in Block(finish))
        {
            var first = line.Head[0];
            if (first.Is("pick") && finish.Body!.Count > 1) throw new ScriptFault(first, ContentCodes.BadValue, "a 'finish' with a 'pick' holds nothing else: put the whole prize in it.");
            if (!first.Is("pick") && !HuntWords.Contains(first.Text)) throw Unknown(first, [.. HuntWords, "pick"], $"'{first.Text}' cannot stand in the prize of a hunt. There are 'pick', {string.Join(", ", HuntWords.Select(x => $"'{x}'"))}.");
        }

        var pay = Paid(finish.Head[0], null, finish, new Context(steps[0]) { Picks = true });
        string[] over = [ScriptPick.Roll, .. ScriptBook.Counts];
        var whole = pay with { Sets = [.. pay.Sets, .. over.Select(f => new SetAct(pay.Line, f, 0, false, 0, 0))] };
        _pays[_pays.IndexOf(pay)] = whole;
        foreach (var step in steps) step.Done = [whole];
        _steps.AddRange(steps);
        _books.Add(new ScriptBook(item, name.Text, [.. steps.Select(s => s.Index)], whole));
    }

    /// <summary>The item that begins the quest and the list of hunts have one name: neither is there without the other</summary>
    private void OneBookForEachUse()
    {
        foreach (var use in _uses.Where(u => u.Begins && !_books.Exists(b => b.Item == u.Item))) Fault(_names[use.Name], ContentCodes.MissingField, $"'on use {use.Name}' begins a hunt, and there is no 'hunts {use.Name}' to draw it from.");
        foreach (var book in _books.Where(b => !_uses.Exists(u => u.Item == b.Item))) Fault(_names[book.Name], "never_reached", $"nothing gives the 'hunts {book.Name}': write 'on use {book.Name}' in 'start'.");
    }

    private ScriptStep HuntOf(Node line, Token book, bool alone, int index, List<ScriptStep> before)
    {
        NoBlock(line);
        var w = new Words(line.Head);
        w.Need("kill");
        var kinds = new List<(uint[] Monsters, int Count, string Key, ScriptText Said)>();
        var name = "";
        do
        {
            var count = w.Number("how many", 1, 10_000);
            var monster = w.Next("the name of the monster");
            var numbers = Known(_monsters, monster, "monster");
            if (_byLevel.ContainsKey(monster.Text)) throw new ScriptFault(monster, ContentCodes.BadValue, $"'{monster.Text}' is another monster for each level: name the monster itself.");
            if (kinds.Count == ScriptBook.Counts.Length) throw new ScriptFault(monster, ContentCodes.OverLimit, "a hunt asks for two kinds of monster at most.");
            if (kinds.Exists(k => k.Monsters.Intersect(numbers).Any())) throw new ScriptFault(monster, ContentCodes.DuplicateName, $"'{monster.Text}' is in this hunt already.");
            if (kinds.Count == 0)
            {
                name = $"hunt_{book.Text}_{monster.Text}";
                if (name.Length > 32) throw new ScriptFault(monster, "bad_name", $"'{monster.Text}' is too long a name for this hunt, which is saved as '{name}': 32 letters is the most.");
                if (before.Exists(s => s.Name == name)) throw new ScriptFault(monster, ContentCodes.DuplicateName, $"another hunt of this list begins with '{monster.Text}', and he is saved in it by that name. Put the other kind first, or give the monster a second name.");
            }

            var key = kinds.Count == 0 ? name : $"{name}.2";
            kinds.Add((numbers, count, $"{key}.step", Called(w, monster, numbers, count, key)));
        }
        while (w.Take("and"));
        w.End();
        var step = new ScriptStep { Name = name, Index = index, Hunted = [.. kinds.Select(k => k.Said)] };
        for (var i = 0; i < kinds.Count; i++) step.Goals.Add(new ScriptGoal(GoalKind.Kill, ScriptBook.Counts[i], kinds[i].Count, kinds[i].Monsters, [], kinds[i].Key) { Alone = alone });
        _stepAt[name] = line.Head[0];
        _places[$"/steps/{index}"] = ScriptReader.Place(line.Head[0].Line, line.Head[0].Column);
        return step;
    }

    /// <summary><c>pick 2, or all 10% { experience 5000 or 10000 ... }</c></summary>
    private ScriptPick Pick(Token at, Words w, Node node)
    {
        var count = w.Number("how many parts of the prize", 1, 10);
        var all = 0;
        if (w.Take(","))
        {
            w.Need("or");
            w.Need("all");
            all = w.Number("the chance of all", 1, 99);
            w.Need("%");
        }

        w.End();
        var parts = new List<RewardDef[]>();
        foreach (var line in Block(node))
        {
            NoBlock(line);
            var words = new Words(line.Head);
            var what = words.Next("what is given");
            if (!PickWords.Contains(what.Text)) throw Unknown(what, PickWords, $"'{what.Text}' cannot stand in 'pick'. There are 'experience', 'yang' and 'item'.");
            if (!what.Is("item") && parts.Exists(p => p[0].Items.Length == 0 && p[0].Yang > 0 == what.Is("yang"))) throw new ScriptFault(what, ContentCodes.DuplicateName, $"'{what.Text}' is there twice.");
            var or = new List<RewardDef>();
            do
            {
                if (what.Is("item"))
                {
                    var many = words.Number("how many", 1, 255);
                    or.Add(new RewardDef(0, 0, [new ItemDef(OneItem(words, "drawn"), (byte)many, [], [])]));
                    continue;
                }

                var amount = (uint)words.Number($"the {what.Text}", 1, int.MaxValue);
                or.Add(what.Is("yang") ? new RewardDef(amount, 0, []) : new RewardDef(0, amount, []));
            }
            while (words.Take("or"));
            words.End();
            parts.Add([.. or]);
        }

        if (count >= parts.Count) throw new ScriptFault(at, ContentCodes.BadValue, $"'pick {count}' draws from more than {count} parts, and there {(parts.Count == 1 ? "is 1" : $"are {parts.Count}")}. What he always gets needs no 'pick'.");
        return new ScriptPick(count, all, [.. parts]);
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
