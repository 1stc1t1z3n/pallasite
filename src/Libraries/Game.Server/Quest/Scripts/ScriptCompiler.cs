using System.Security.Cryptography;
using Pallasite.Game.Content;
using Pallasite.Game.Quest.Files;

namespace Pallasite.Game.Quest.Scripts;

/// <summary>
/// The second half of reading a script (docs/design/quests/quest-language.md): what each line means, and everything that can be known without a realm. Every
/// fault is a sentence for somebody who does not program, with its place; none stops the reading of the others. The statements are in <c>ScriptCompiler.Events.cs</c>,
/// the texts in <c>ScriptCompiler.Texts.cs</c>, what the whole script must hold in <c>ScriptCompiler.Whole.cs</c>
/// </summary>
internal sealed partial class ScriptCompiler
{
    public const string Suffix = ".quest";
    /// <summary>One arrow for each: a quest has 15 on the map</summary>
    public const int MaxPlaces = 15;

    /// <summary>One bit for each in what the arrow over a person looks at</summary>
    public const int MaxPeriods = 8;

    public const int MaxBytes = 64 * 1024, MaxSteps = 64, MaxGoals = 6, MaxEvents = 12, MaxActs = 5000;

    /// <summary>The words of one line, and of the whole script, after what the pieces are given stands in them</summary>
    private const int MaxLineWords = 400, MaxWords = 200_000;

    // what the page describes and a later part of the work brings: said as such, so that nobody looks for a typing error
    private static readonly HashSet<string> Later = new(StringComparer.Ordinal)
    {
        "boss", "wait", "spawn", "move",
        "let", "forget", "wears", "near", "party_size", "login", "lost",
    };

    internal static readonly HashSet<string> Reserved = new(StringComparer.Ordinal)
    {
        "level", "class", "kingdom", "skill_path", "path_point", "party_size", "now", "done", "rest", "day", ScriptDefinition.RoundAt, "kind", "quest", "map", "has", "wears", "near", "chance", "horse_level", "horse_health", "horse_stamina", "mounted", "alignment", "skill_grade", "training_ready", "training_allowed", "training_cost", "trained", "not", "and", "or", "is",
        "if", "else", "otherwise", "yes", "no", "none", "a", "b", "tell", "page", "choose", "option", "again", "go", "stop", "set", "add", "finish", "pay", "together", "take", "yang", "open", "on", "by",
        "title", "counter", "letter", "start",
    };

    private sealed record Piece(string[] Names, Node Node);

    private readonly string _file;
    private readonly ContentReport _report;
    private readonly HashSet<(int, int, string)> _said = [];
    private readonly Dictionary<string, Token> _names = new(StringComparer.Ordinal); // every name of the script but the steps', with the place it was given
    private readonly Dictionary<string, uint[]> _npcs = new(StringComparer.Ordinal);
    private readonly Dictionary<string, uint[]> _monsters = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ScriptLevel[]> _byLevel = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ScriptServerNumber> _server = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _spots = new(StringComparer.Ordinal); // the places, to their names in the realm's options
    private readonly Dictionary<string, string> _periods = new(StringComparer.Ordinal); // the periods, in the same way
    private readonly Dictionary<string, uint[]> _items = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ScriptVariable> _saved = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (ScriptStep Step, ScriptGoal Goal)> _goals = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Piece> _pieces = new(StringComparer.Ordinal);
    private readonly HashSet<string> _called = new(StringComparer.Ordinal);
    private readonly List<ScriptStep> _steps = [];
    private readonly Dictionary<string, Token> _stepAt = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<ScriptWas>> _stepWas = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<string>> _flagWas = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _places = new(StringComparer.Ordinal);
    private readonly List<PayAct> _pays = [];
    private readonly HashSet<uint> _taken = [];
    private readonly HashSet<string> _reads = new(StringComparer.Ordinal); // the quests that a condition names
    private readonly HashSet<string> _maps = new(StringComparer.Ordinal);
    private readonly List<ScriptBareName> _bare = [];
    private int _acts, _words;
    private bool _tooLong, _failed;

    private ScriptCompiler(string file, ContentReport report)
    {
        _file = file;
        _report = report;
    }

    /// <param name="file">The name shown in a fault: <c>quests/shipped/sino_03.quest</c></param>
    /// <param name="bytes">The file as it is</param>
    /// <param name="report">Where the faults go</param>
    /// <returns>The quest, or null when the file has an error</returns>
    public static QuestDefinition? Read(string file, byte[] bytes, ContentReport report)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        ArgumentNullException.ThrowIfNull(report);
        if (bytes.Length > MaxBytes)
        {
            report.Error(file, "", ContentCodes.TooBig, $"The file has {bytes.Length} bytes; at most {MaxBytes} are read.");
            return null;
        }

        if (ContentFiles.Decode(file, bytes, report) is not { } text) return null;
        var compiler = new ScriptCompiler(file, report);
        var script = compiler.Compile(text);
        if (script is null || compiler._failed) return null;
        return compiler.Definition(script, Convert.ToHexString(SHA256.HashData(bytes))[..12].ToLowerInvariant());
    }

    // ---- faults

    private readonly HashSet<int> _unread = []; // lines the parser could not read: whatever else is wrong there follows from that

    private void Fault(int line, int column, string code, string message, bool warning = false)
    {
        if (_unread.Contains(line)) return;
        if (!_said.Add((line, column, message))) return; // a piece that is used twice has its faults once
        var place = ScriptReader.Place(line, column);
        if (warning) _report.Warn(_file, place, code, message);
        else
        {
            _report.Error(_file, place, code, message);
            _failed = true;
        }
    }

    private void Fault(Token? at, string code, string message, bool warning = false) => Fault(at?.Line ?? 1, at?.Column ?? 1, code, message, warning);

    /// <summary>Runs the reading of one statement: its fault is reported and the next one is read</summary>
    /// <returns>Whether it had no fault</returns>
    private bool Try(Action read)
    {
        try
        {
            read();
            return true;
        }
        catch (ScriptFault e)
        {
            Fault(e.At, e.Code, e.Message);
            return false;
        }
    }

    /// <summary>The words of a line, read one after the other</summary>
    private sealed class Words(List<Token> all, Token? from = null)
    {
        private int _at;

        public Token Last => _at > 0 ? all[_at - 1] : from ?? all[0];

        public Token? Peek => _at < all.Count ? all[_at] : null;

        public Token? After => _at + 1 < all.Count ? all[_at + 1] : null;

        public Token? Third => _at + 2 < all.Count ? all[_at + 2] : null;

        public bool Take(string text)
        {
            if (Peek?.Is(text) != true) return false;
            _at++;
            return true;
        }

        public Token Next(string wanted)
        {
            if (Peek is not { } t) throw new ScriptFault(Last, "syntax", $"the line ends too early: {wanted} is missing.");
            _at++;
            return t;
        }

        public Token Of(TokenKind kind, string wanted)
        {
            var t = Next(wanted);
            return t.Kind == kind ? t : throw new ScriptFault(t, "syntax", $"{wanted} should stand here.");
        }

        public void Need(string text)
        {
            var t = Next($"'{text}'");
            if (!t.Is(text)) throw new ScriptFault(t, "syntax", $"'{text}' should stand here.");
        }

        public int Number(string wanted, int min, int max)
        {
            var t = Next(wanted);
            if (t.Kind != TokenKind.Number) throw new ScriptFault(t, "syntax", $"a number should stand here: {wanted}.");
            if (!int.TryParse(t.Text, out var n) || n < min || n > max) throw new ScriptFault(t, ContentCodes.OverLimit, $"{wanted} goes from {min} to {max}.");
            return n;
        }

        public void End()
        {
            if (Peek is { } t) throw new ScriptFault(t, "syntax", "the line should end before this word.");
        }
    }

    private static ScriptFault Unknown(Token word, IEnumerable<string> known, string what)
    {
        if (Later.Contains(word.Text)) return new ScriptFault(word, "not_built", $"'{word.Text}' is a word of the language that this server does not have yet.");
        var near = ScriptReader.Nearest(word.Text, known);
        return new ScriptFault(word, "unknown_name", $"{what}{(near is null ? "" : $" Did you mean '{near}'?")}");
    }

    private static T Known<T>(Dictionary<string, T> names, Token word, string what)
    {
        if (word.Kind != TokenKind.Word) throw new ScriptFault(word, "syntax", $"the name of {what} should stand here.");
        return names.TryGetValue(word.Text, out var value) ? value : throw Unknown(word, names.Keys, $"there is no {what} called '{word.Text}' in this quest.");
    }

    // ---- names

    private static void CheckName(Token name, int most = ScriptReader.MaxName)
    {
        if (name.Text.Length > most) throw new ScriptFault(name, "bad_name", $"a name has {most} letters at most.");
        if (name.Text[0] == '_' || name.Text.StartsWith("paid_", StringComparison.Ordinal)) throw new ScriptFault(name, "bad_name", "names that begin with '_' or 'paid_' belong to the server.");
        if (Reserved.Contains(name.Text)) throw new ScriptFault(name, "bad_name", $"'{name.Text}' is a word of the language. Choose another name.");
    }

    private Token NewName(Words w, string what)
    {
        var name = w.Of(TokenKind.Word, $"the name of {what}");
        CheckName(name);
        if (_names.TryGetValue(name.Text, out var first)) throw new ScriptFault(name, ContentCodes.DuplicateName, $"the name '{name.Text}' is already used on line {first.Line}.");
        _names[name.Text] = name;
        return name;
    }

    // ---- the file

    private ScriptDefinition? Compile(string text)
    {
        var lines = ScriptReader.Lines(text, (line, column, message) =>
        {
            Fault(line, column, "syntax", message);
            _unread.Add(line);
        });
        if (lines.FirstOrDefault(l => l.Count > 0) is not { } top)
        {
            Fault(1, 1, "syntax", "the file is empty.");
            return null;
        }

        if (top[0].Kind != TokenKind.Comment) Fault(top[0], "no_comment", "begin the file with a comment (//) that says in plain words what the quest does.", warning: true);
        var whole = _unread.Count == 0; // a line that could not be read may hold the brace
        var tree = ScriptReader.Tree(lines, (at, message) =>
        {
            if (whole) Fault(at, "syntax", message);
        }, out var broken);
        if (broken) return null; // what follows from a missing '}' would hide it
        if (tree.Count == 0) return null;

        string? id = null;
        TextPair? title = null;
        if (!tree[0].Head[0].Is("quest")) Fault(tree[0].Head[0], "syntax", "the first line is the quest: quest its_name \"título\" | \"title\".");
        Node? start = null;
        var steps = new List<Node>();
        var several = new List<Node>();
        var late = new List<Node>();
        var uses = new List<Node>();
        var hunts = new List<Node>();
        var books = new List<Node>();
        foreach (var node in tree)
        {
            Try(() =>
            {
                var w = new Words(node.Head);
                var first = w.Next("a word");
                if (node.Next is { } next && first.Text != "text") throw new ScriptFault(next.Head[0], "syntax", $"'{next.Head[0].Text}' does not belong here.");
                switch (first.Text)
                {
                    case "quest":
                        if (id is not null) throw new ScriptFault(first, ContentCodes.DuplicateName, "a file has one quest.");
                        var name = w.Of(TokenKind.Word, "the id of the quest");
                        id = name.Text;
                        if (id.Length > 32 || id[0] == '_') throw new ScriptFault(name, "bad_name", "the id of a quest has up to 32 letters and does not begin with '_'.");
                        if (id == QuestTexts.Realm) throw new ScriptFault(name, "bad_name", "'realm' is the texts file of the whole realm, not a quest.");
                        if (Path.GetFileName(_file) is var own && own != id + Suffix) throw new ScriptFault(name, "bad_name", $"the quest '{id}' must be in a file called '{id}{Suffix}'.");
                        title = TitleOf(w);
                        NoBlock(node);
                        break;
                    case "npc" or "monster" or "item":
                        Number(w, first.Text, node);
                        break;
                    case "place":
                        Place(w);
                        NoBlock(node);
                        break;
                    case "period":
                        Period(w);
                        NoBlock(node);
                        break;
                    case "saved":
                        Saved(w);
                        NoBlock(node);
                        break;
                    case "server":
                        Server(w);
                        NoBlock(node);
                        break;
                    case "text" or "counter" or "full" or "busy":
                        late.Add(node); // the texts name persons, monsters and variables that may stand below them
                        break;
                    case "piece":
                        NewPiece(w, node);
                        break;
                    case "start":
                        w.End();
                        if (node.Body is null) throw new ScriptFault(first, "syntax", "'start' opens a block: start {");
                        if (start is not null) throw new ScriptFault(first, ContentCodes.DuplicateName, "a quest has one 'start'.");
                        start = node;
                        break;
                    case "step":
                        steps.Add(node);
                        break;
                    case "hunt":
                        hunts.Add(node);
                        break;
                    case "hunts":
                        books.Add(node);
                        break;
                    case "steps":
                        several.Add(node);
                        break;
                    case "on":
                        uses.Add(node);
                        break;
                    default:
                        throw Unknown(first, ["quest", "npc", "monster", "item", "place", "period", "saved", "server", "text", "counter", "full", "busy", "piece", "start", "step", "steps", "hunt", "hunts", "on"], $"'{first.Text}' cannot stand here. At the top of the file there are names, texts, 'start', steps, hunts, pieces and 'on use'.");
                }
            });
        }

        ScriptText? full = null, busy = null;
        foreach (var node in steps) Try(() => StepHead(node));
        foreach (var node in several) Try(() => Several(node));
        foreach (var step in _steps) StepGoals(step, _bodies[step.Name]);
        foreach (var node in late)
        {
            Try(() =>
            {
                var w = new Words(node.Head);
                switch (w.Next("a word").Text)
                {
                    case "text": NamedText(w, node); break;
                    case "counter": FixedText(w, "counter", TextUse.Counter); NoBlock(node); break;
                    case "full": full = Speech(w); w.End(); NoBlock(node); break;
                    default: busy = Speech(w); w.End(); NoBlock(node); break;
                }
            });
        }

        foreach (var step in _steps) StepEvents(step, _bodies[step.Name]);
        foreach (var node in uses) Try(() => Use(node));
        foreach (var node in hunts) Try(() => Hunt(node, last: node == hunts[^1]));
        foreach (var node in books) Try(() => Book(node));
        var used = uses.Count > 0;
        if (used && (start ?? steps.FirstOrDefault() ?? hunts.FirstOrDefault() ?? books.FirstOrDefault()) is { } other) Fault(other.Head[0], ContentCodes.BadValue, "a quest with 'on use' has no 'start' and no steps: what the item does stands in the 'on use' alone.");
        if (used && _saved.Count > 0) Fault(_names[_saved.Keys.First()], ContentCodes.BadValue, "a quest with 'on use' remembers nothing, so it has no 'saved'.");
        if (!used && start is null) Fault(tree[0].Head[0], ContentCodes.MissingField, "the quest has no 'start': who gives it, and to whom.");
        if (!used && _steps.Count == 0 && hunts.Count == 0 && books.Count == 0) Fault(tree[0].Head[0], ContentCodes.MissingField, "the quest has no step.");
        if (steps.Count > MaxSteps) Fault(steps[MaxSteps].Head[0], ContentCodes.OverLimit, $"a quest has {MaxSteps} steps at most.");
        if (hunts.Count > MaxSteps) Fault(hunts[MaxSteps].Head[0], ContentCodes.OverLimit, $"a quest has {MaxSteps} hunts at most. Put the others in a second quest, with 'after {id}' in its 'start'.");
        if (hunts.Count > 0 && (steps.FirstOrDefault() ?? several.FirstOrDefault()) is { } step1) Fault(step1.Head[0], ContentCodes.BadValue, "a quest of hunts has no steps: each 'hunt' is all that he does.");
        if (_books.Count > 0 && _steps.Count > MaxSteps) Fault(_stepAt[_steps[MaxSteps].Name], ContentCodes.OverLimit, $"a quest has {MaxSteps} hunts at most, in all its lists together.");
        if (books.Count > 0 && (steps.FirstOrDefault() ?? several.FirstOrDefault() ?? hunts.FirstOrDefault()) is { } step2) Fault(step2.Head[0], ContentCodes.BadValue, "a quest with 'hunts' has nothing else to do: no 'step' and no 'hunt'.");
        if (hunts.Count + books.Count > 0 && _saved.Count > 0) Fault(_names[_saved.Keys.First()], ContentCodes.BadValue, "a quest of hunts remembers by itself which one he is in, so it has no 'saved'.");
        if (id is null || title is null || !used && (start is null || _steps.Count == 0)) return null;
        var begin = new StartParts { From = used ? "" : null };
        if (start is not null) Try(() => Start(start, begin, hunts.Count > 0));
        if (books.Count > 0 && _books.Count == books.Count) OneBookForEachUse();
        if (_tooLong || begin.From is null) return null;
        var script = new ScriptDefinition
        {
            Id = id, Title = title, From = begin.From, ByItself = begin.ByItself, Hunts = [.. _hunts], Books = [.. _books], Uses = [.. _uses], MinLevel = _hunts.Count > 0 ? _hunts[0].Level : begin.Min, MaxLevel = begin.Max, TooLow = begin.TooLow, Classes = begin.Classes,
            Kingdoms = begin.Kingdoms, After = begin.After, When = begin.When, Reads = [.. begin.After.Union(begin.Reads)], Maps = [.. _maps], PlaceNames = _spots, Places = [.. _spots.Values.Distinct(StringComparer.Ordinal)], BareNames = [.. _bare], Offer = begin.Offer, Accepted = begin.Accepted, Accept = begin.Accept, Refuse = begin.Refuse, Refused = begin.Refused,
            During = begin.During, Grace = begin.Grace, Away = begin.Away, EachTime = begin.EachTime, Periods = [.. _periods.Values.Distinct(StringComparer.OrdinalIgnoreCase)], PeriodNames = _periods,
            Rest = begin.Rest, Repeats = begin.Repeats, ServerNumbers = _server, Full = full, Busy = busy, Steps = [.. _steps], Pays = _pays, Bonuses = [.. _pays.SelectMany(p => p.Bonuses.Select(b => (p.Mark!, b)))], Taken = [.. _taken], Texts = _texts, Saved = [.. _saved.Values.Where(v => !v.Limit).Select(v => v.Name)], Variables = _saved, StepWas = _stepWas, FlagWas = _flagWas, PaidWhen = _paidWhen, OldFlags = [.. _stepWas.Values.SelectMany(w => w).SelectMany(w => w.When).Select(x => x.Flag).Concat(_paidWhen.SelectMany(p => p.When).Select(x => x.Flag)).Distinct(StringComparer.Ordinal).Where(f => !IsSaved(f))],
            Persons = [.. _npcs.Keys],
            Names = _npcs.Concat(_monsters).Concat(_items).ToDictionary(StringComparer.Ordinal),
        };
        foreach (var piece in _pieces.Where(p => !_called.Contains(p.Key))) Fault(piece.Value.Node.Head[0], "never_used", $"no line uses the piece '{piece.Key}', so nothing in it was checked.", warning: true);
        Whole(script);
        return script;
    }

    private static void NoBlock(Node node)
    {
        if (node.Body is not null) throw new ScriptFault(node.Head[0], "syntax", $"'{node.Head[0].Text}' does not open a block.");
    }

    private static List<Node> Block(Node node) =>
        node.Body ?? throw new ScriptFault(node.Head[0], "syntax", $"'{node.Head[0].Text}' opens a block: end the line with '{{'.");

    /// <summary><c>npc captain = 20355</c>, <c>monster prey = 105, 109</c>, <c>item helmet = by class { warrior 12200 ... }</c></summary>
    private void Number(Words w, string what, Node node)
    {
        var name = NewName(w, what == "npc" ? "the person" : $"the {what}");
        w.Need("=");
        if (what == "item" && w.Take("by"))
        {
            _items[name.Text] = [1]; // kept even when a class has a fault, so that nothing follows from it
            _items[name.Text] = [.. ByClass(w, node, name, (words, _) => EachPath(words)).SelectMany(each => each)];
            return;
        }

        if (what == "monster" && w.Take("by"))
        {
            _monsters[name.Text] = [1]; // kept, as above
            _byLevel[name.Text] = [new ScriptLevel(0, [1], null)];
            _byLevel[name.Text] = ByLevel(w, node, name);
            _monsters[name.Text] = [.. _byLevel[name.Text].SelectMany(e => e.Monsters).Distinct()];
            foreach (var n in _monsters[name.Text]) _places.TryAdd($"/monsters/{n}", ScriptReader.Place(name.Line, name.Column));
            return;
        }

        var numbers = new List<uint>();
        do numbers.Add(TableNumber(w)); while (what != "item" && w.Take(","));
        w.End();
        NoBlock(node);
        _places[$"/{what}/{name.Text}"] = ScriptReader.Place(name.Line, name.Column);
        if (what == "npc")
        {
            _npcs[name.Text] = [.. numbers.Distinct()];
            _places[$"/npcs/{name.Text}"] = ScriptReader.Place(name.Line, name.Column);
        }
        else if (what == "item") _items[name.Text] = [numbers[0]];
        else
        {
            _monsters[name.Text] = [.. numbers];
            foreach (var n in numbers) _places.TryAdd($"/monsters/{n}", ScriptReader.Place(name.Line, name.Column));
        }
    }

    /// <summary>The block of <c>by level</c>: <c>to 12: 105, 109</c>, <c>to 15: 106</c>, <c>above: 107</c>, each with the words for its monsters or not. The levels rise and the last line takes all the others</summary>
    private ScriptLevel[] ByLevel(Words w, Node node, Token name)
    {
        var what = w.Next("'level'");
        if (!what.Is("level")) throw new ScriptFault(what, "syntax", "'level' should stand here: by level {");
        w.End();
        if (_byLevel.Count > 1) throw new ScriptFault(name, ContentCodes.DuplicateName, "a quest has one 'by level': the server remembers one choice for the player.");
        var entries = new List<ScriptLevel>();
        var above = false;
        foreach (var line in Block(node))
        {
            var words = new Words(line.Head);
            var first = words.Of(TokenKind.Word, "'to' or 'above'");
            if (above) throw new ScriptFault(first, ContentCodes.BadValue, "nothing comes after 'above': it takes every level that is left.");
            var max = 0;
            if (first.Is("above")) above = true;
            else if (first.Is("to"))
            {
                max = words.Number("the highest level", 1, 250);
                if (entries.Count > 0 && max <= entries[^1].Max) throw new ScriptFault(words.Last, ContentCodes.BadValue, $"the levels must rise: 'to {max}' comes after 'to {entries[^1].Max}'.");
            }
            else throw Unknown(first, ["to", "above"], "a line of 'by level' is 'to 12: 105, 109' or, the last one, 'above: 107'.");

            words.Need(":");
            var monsters = new List<uint>();
            do monsters.Add(TableNumber(words)); while (words.Take(","));
            var called = words.Peek is null ? null : Text(words, TextUse.Talk, $"{name.Text}.{(above ? "above" : $"to{max}")}");
            words.End();
            if (called is not null && entries.Count > 0 && entries[^1].Words is null || called is null && entries.Exists(e => e.Words is not null)) throw new ScriptFault(first, ContentCodes.MissingField, "either every line has words for its monsters, or none has.");
            if (entries.Exists(e => e.Monsters[0] == monsters[0])) throw new ScriptFault(first, ContentCodes.DuplicateName, $"another line begins with {monsters[0]} too. The first number of each line is what the server remembers, so it must be another one.");
            entries.Add(new ScriptLevel(max, [.. monsters], called));
        }

        if (!above) throw new ScriptFault(name, ContentCodes.MissingField, $"'{name.Text}' has nothing for the highest levels. End it with 'above: 107', so that no level is left out.");
        return [.. entries];
    }

    [System.Text.RegularExpressions.GeneratedRegex(@"^[a-z0-9_]{1,32}(\{kingdom\})?$", System.Text.RegularExpressions.RegexOptions.CultureInvariant)]
    private static partial System.Text.RegularExpressions.Regex ServerName();

    /// <summary><c>server bells = "bell_{kingdom}"</c>, with <c>shared</c> at the end when another quest adds to it too</summary>
    private void Server(Words w)
    {
        var name = NewName(w, "the number of the server");
        w.Need("=");
        var number = w.Of(TokenKind.Text, "the name the server keeps it under, between quotes");
        if (!ServerName().IsMatch(number.Text)) throw new ScriptFault(number, "bad_name", "a number of the server is called by lower case letters, digits and '_', 32 at most, and may end in {kingdom}: then each kingdom has its own.");
        _server[name.Text] = new ScriptServerNumber(number.Text, w.Take("shared"));
        _places[$"/server/{name.Text}"] = ScriptReader.Place(name.Line, name.Column);
        w.End();
    }

    [System.Text.RegularExpressions.GeneratedRegex(@"^[a-z0-9_]{1,32}(\{kingdom\})?$", System.Text.RegularExpressions.RegexOptions.CultureInvariant)]
    private static partial System.Text.RegularExpressions.Regex PlaceName();

    /// <summary><c>place mill = "old_mill"</c>, <c>place gate = "gate_{kingdom}"</c>: where that is stands in the options of the realm</summary>
    private void Place(Words w)
    {
        var name = NewName(w, "the place");
        w.Need("=");
        var place = w.Of(TokenKind.Text, "the name of the place in the options of the realm, between quotes");
        if (!PlaceName().IsMatch(place.Text)) throw new ScriptFault(place, "bad_name", "a place is called by lower case letters, digits and '_', 32 at most, as in Game:Quests:Places of the realm, and may end in {kingdom}: then each kingdom has its own.");
        _spots[name.Text] = place.Text;
        for (var kingdom = 1; kingdom <= 3; kingdom++) _places[$"/places/{ScriptDefinition.PlaceIn(place.Text, kingdom)}"] = ScriptReader.Place(name.Line, name.Column);
        w.End();
    }

    /// <summary><c>period feast = "halloween"</c>: when that is stands in the options of the realm</summary>
    private void Period(Words w)
    {
        var name = NewName(w, "the period");
        w.Need("=");
        var period = w.Of(TokenKind.Text, "the name of the period in the options of the realm, between quotes");
        if (string.IsNullOrWhiteSpace(period.Text) || period.Text.Length > 64) throw new ScriptFault(period, "bad_name", "a period is called as in Game:Periods:Dates of the realm, with 64 letters at most.");
        if (_periods.Count == MaxPeriods) throw new ScriptFault(name, ContentCodes.OverLimit, $"a quest has {MaxPeriods} periods at most.");
        _periods[name.Text] = period.Text;
        _places[$"/periods/{period.Text}"] = ScriptReader.Place(name.Line, name.Column);
        w.End();
    }

    private static uint TableNumber(Words w)
    {
        var t = w.Of(TokenKind.Number, "the number of the realm's tables");
        return uint.TryParse(t.Text, out var n) && n > 0 ? n : throw new ScriptFault(t, ContentCodes.BadValue, "this is not a number of the realm's tables.");
    }

    /// <summary><c>1003, path b 2003</c>: one number for the class, and another for who is on a path (<see cref="PathNames"/>: none, a, b)</summary>
    private static uint[] EachPath(Words w)
    {
        var all = TableNumber(w);
        uint[] each = [all, all, all];
        while (w.Take(","))
        {
            w.Need("path");
            var path = w.Of(TokenKind.Word, "a path");
            if (Array.IndexOf(PathNames, path.Text) is var i && i < 0) throw Unknown(path, PathNames, $"there is no path '{path.Text}'. There are {string.Join(", ", PathNames)}.");
            each[i] = TableNumber(w);
        }

        return each;
    }

    /// <summary>
    /// The block of <c>by class</c>: one line for each of the four classic classes. The Lycan's line may be left out, and he
    /// then has the warrior's (our choice)
    /// </summary>
    private static T[] ByClass<T>(Words w, Node node, Token name, Func<Words, string, T> read)
    {
        var what = w.Next("'class'");
        if (!what.Is("class")) throw new ScriptFault(what, "syntax", "'class' should stand here: by class {");
        return Each(w, node, name, read, ClassNames, "class");
    }

    private static T[] Each<T>(Words w, Node node, Token name, Func<Words, string, T> read, string[] cases, string kind)
    {
        w.End();
        var each = new Dictionary<string, T>(StringComparer.Ordinal);
        foreach (var line in Block(node))
        {
            var words = new Words(line.Head);
            var of = words.Of(TokenKind.Word, $"a {kind}");
            if (!cases.Contains(of.Text)) throw Unknown(of, cases, $"there is no {kind} '{of.Text}'. There are {string.Join(", ", cases)}.");
            if (!each.TryAdd(of.Text, read(words, of.Text))) throw new ScriptFault(of, ContentCodes.DuplicateName, $"'{of.Text}' is there twice.");
            words.End();
        }

        if (cases == ClassNames && !each.ContainsKey("lycan") && each.TryGetValue("warrior", out var warriors)) each.Add("lycan", warriors);
        if (cases.FirstOrDefault(c => !each.ContainsKey(c)) is { } missing) throw new ScriptFault(name, ContentCodes.MissingField, $"'{name.Text}' has nothing for {missing}. Every {kind} must be there.");
        return [.. cases.Select(c => each[c])];
    }

    /// <summary>An item that is the same one for everybody</summary>
    private uint OneItem(Words w, string what) => OneItemOf(w.Next("the name of the item"), what);

    private uint OneItemOf(Token name, string what)
    {
        return Known(_items, name, "item") is [var one] ? one : throw new ScriptFault(name, ContentCodes.BadValue, $"'{name.Text}' is another item for each class: it can be given or worn, not {what}.");
    }

    /// <summary><c>saved tries number 0 to 9</c>, <c>saved warned yes or no</c>, <c>saved way one of force = 1, bait = 2</c>, <c>saved ready_at time</c>, <c>saved paid yang</c>, each with <c>was old_name</c></summary>
    private void Saved(Words w)
    {
        var name = NewName(w, "the saved variable");
        var kind = w.Of(TokenKind.Word, "what it holds ('number 0 to 9', 'yes or no', 'one of ...', 'time' or 'yang')");
        switch (kind.Text)
        {
            case "number":
                var min = w.Number("the lowest number", 0, int.MaxValue);
                w.Need("to");
                var max = w.Number("the highest number", 0, int.MaxValue);
                if (max <= min) throw new ScriptFault(w.Last, ContentCodes.BadValue, "the highest number must be above the lowest.");
                _saved[name.Text] = new ScriptVariable(name.Text, min, max, null);
                break;
            case "time":
                _saved[name.Text] = new ScriptVariable(name.Text, 0, int.MaxValue, null) { Time = true };
                break;
            case "yang":
                _saved[name.Text] = new ScriptVariable(name.Text, 0, int.MaxValue, null) { Yang = true };
                break;
            case "yes":
                w.Need("or");
                w.Need("no");
                _saved[name.Text] = new ScriptVariable(name.Text, 0, 1, YesNo);
                break;
            case "one":
                w.Need("of");
                var words = new Dictionary<string, int>(StringComparer.Ordinal) { ["none"] = 0 };
                do
                {
                    var word = w.Of(TokenKind.Word, "a word of the choice");
                    if (word.Text == "none") throw new ScriptFault(word, "bad_name", "'none' is there already: it is what a choice holds before it is made.");
                    w.Need("=");
                    var number = w.Number("the number that is saved", 1, 1000);
                    if (words.ContainsValue(number)) throw new ScriptFault(w.Last, ContentCodes.DuplicateName, $"the number {number} is already another word's.");
                    if (!words.TryAdd(word.Text, number)) throw new ScriptFault(word, ContentCodes.DuplicateName, $"the word '{word.Text}' is there twice.");
                }
                while (w.Take(","));
                _saved[name.Text] = new ScriptVariable(name.Text, 0, words.Values.Max(), words);
                break;
            default:
                throw Unknown(kind, ["number", "yes", "one", "time", "yang"], "a saved variable holds 'number 0 to 9', 'yes or no', 'one of first = 1, second = 2', 'time' or 'yang'.");
        }

        if (w.Take("was")) Was(w, name.Text);
        w.End();
    }

    private static readonly Dictionary<string, int> YesNo = new(StringComparer.Ordinal) { ["no"] = 0, ["yes"] = 1 };

    private readonly List<(Token At, string Name, bool Step)> _olds = []; // every 'was', looked at when all the names are known (Whole)

    /// <param name="before">What stood before the old name when it was saved: <c>paid_</c> for a payment</param>
    /// <param name="several">Another one may have had the same old name: the goals and the limits of two steps that were one</param>
    private void Was(Words w, string now, string before = "", bool several = false)
    {
        var old = w.Of(TokenKind.Word, "the name it had before");
        if (_flagWas.TryGetValue(before + old.Text, out var others) && !several) throw new ScriptFault(old, ContentCodes.DuplicateName, $"'{old.Text}' is already the old name of '{others[0]}'.");
        if (others is null) _flagWas[before + old.Text] = [now];
        else others.Add(now);
        _olds.Add((old, before + old.Text, false));
    }

    /// <summary><c>was open</c>, or <c>was open when part is 2 and way is 1</c>: one old step may have become several, by the numbers that were saved with it</summary>
    private void StepWas(Words w, string now)
    {
        var old = w.Of(TokenKind.Word, "the name it had before");
        var when = new List<(string, int)>();
        if (w.Take("when"))
        {
            do
            {
                var flag = w.Of(TokenKind.Word, "the saved name it was told by").Text;
                w.Need("is");
                when.Add((flag, w.Number("what it held", 0, int.MaxValue)));
            }
            while (w.Take("and"));
        }

        if (!_stepWas.TryGetValue(old.Text, out var all)) _stepWas[old.Text] = all = [];
        if (all.Find(o => o.When.Length == 0) is { } first) throw new ScriptFault(old, ContentCodes.DuplicateName, $"'{old.Text}' is already the old name of '{first.Now}'.");
        all.Add(new ScriptWas(now, [.. when]));
        _olds.Add((old, old.Text, true));
    }

    private void NewPiece(Words w, Node node)
    {
        var name = NewName(w, "the piece");
        w.Need("(");
        var names = new List<string>();
        while (!w.Take(")"))
        {
            if (names.Count > 0) w.Need(",");
            var given = w.Of(TokenKind.Word, "a name that the piece takes");
            CheckName(given);
            if (names.Contains(given.Text)) throw new ScriptFault(given, ContentCodes.DuplicateName, $"'{given.Text}' is there twice.");
            names.Add(given.Text);
        }

        if (names.Count > 4) throw new ScriptFault(name, ContentCodes.OverLimit, "a piece takes 4 names at most.");
        w.End();
        Block(node);
        _pieces[name.Text] = new Piece([.. names], node);
    }

    // ---- the steps, without their events

    private readonly Dictionary<string, List<Node>> _bodies = new(StringComparer.Ordinal);

    private void StepHead(Node node)
    {
        var w = new Words(node.Head);
        w.Need("step");
        var name = w.Of(TokenKind.Word, "the name of the step");
        CheckName(name);
        if (_stepAt.TryGetValue(name.Text, out var first)) throw new ScriptFault(name, ContentCodes.DuplicateName, $"the step '{name.Text}' is already on line {first.Line}.");
        if (w.Take("was")) StepWas(w, name.Text);
        w.End();
        _bodies[name.Text] = [.. Block(node)]; // its own list: 'steps' adds to it
        _stepAt[name.Text] = name;
        _places[$"/steps/{_steps.Count}"] = ScriptReader.Place(name.Line, name.Column);
        _steps.Add(new ScriptStep { Name = name.Text, Index = _steps.Count });
    }

    /// <summary>The server saves something under this name, now</summary>
    private bool IsSaved(string name) => _saved.ContainsKey(name) || _goals.ContainsKey(name) || _marks.ContainsKey(name) || name is "kind" or "day" or ScriptDefinition.RoundAt;

    /// <summary><c>steps ride_2, ride_6 { on done { } }</c>: the same events for each of them. A step that has one of its own of the same kind is a fault, as if it were there twice</summary>
    private void Several(Node node)
    {
        var w = new Words(node.Head);
        w.Need("steps");
        var names = new List<string>();
        do
        {
            var name = w.Of(TokenKind.Word, "the name of a step");
            if (!_bodies.ContainsKey(name.Text)) throw Unknown(name, _bodies.Keys, $"there is no step called '{name.Text}' in this quest.");
            if (names.Contains(name.Text)) throw new ScriptFault(name, ContentCodes.DuplicateName, $"'{name.Text}' is there twice.");
            names.Add(name.Text);
        }
        while (w.Take(","));
        w.End();
        var body = Block(node);
        foreach (var line in body)
        {
            Try(() =>
            {
                if (!line.Head[0].Is("on")) throw new ScriptFault(line.Head[0], ContentCodes.BadValue, "'steps' holds only 'on ...' blocks. Goals, drops and the rest are each step's own.");
                foreach (var name in names) _bodies[name].Add(line);
            });
        }
    }

    internal static readonly string[] StepWords = ["goal", "back", "letter", "drop", "limit", "note", "on"];

    private void StepGoals(ScriptStep step, List<Node> body)
    {
        foreach (var node in body)
        {
            Try(() =>
            {
                var w = new Words(node.Head);
                var first = w.Next("a word");
                if (node.Next is { } next) throw new ScriptFault(next.Head[0], "syntax", $"'{next.Head[0].Text}' does not belong here.");
                switch (first.Text)
                {
                    case "goal":
                        Goal(step, w);
                        NoBlock(node);
                        break;
                    case "back":
                        w.Need("to");
                        var npc = w.Next("the name of the person");
                        Known(_npcs, npc, "person");
                        step.BackName = npc.Text;
                        if (step.BackKey is not null) throw new ScriptFault(first, ContentCodes.DuplicateName, "a step has one 'back to'.");
                        step.BackKey = StepText(w, step.Name + ".back.step");
                        NoBlock(node);
                        break;
                    case "letter":
                        FixedText(w, "letter." + step.Name, TextUse.Letter);
                        NoBlock(node);
                        break;
                    case "drop":
                        _places[$"/steps/{step.Index}/drops/{step.Drops.Count}"] = ScriptReader.Place(first.Line, first.Column);
                        step.Drops.Add(Drop(w));
                        NoBlock(node);
                        break;
                    case "limit":
                        if (step.Limit is not null) throw new ScriptFault(first, ContentCodes.DuplicateName, "a step has one 'limit'.");
                        var until = NewName(w, "the moment it ends");
                        if (w.Take("was")) Was(w, until.Text, several: true);
                        w.Need(":");
                        step.Limit = new ScriptLimit(until.Text, Duration(w));
                        _saved[until.Text] = new ScriptVariable(until.Text, 0, int.MaxValue, null) { Time = true, Limit = true };
                        w.End();
                        break;
                    case "note" or "on": // read when every goal and every step is known
                        break;
                    default:
                        throw Unknown(first, StepWords, $"'{first.Text}' cannot stand here. A step holds 'goal', 'back to', 'letter', 'drop', 'limit', 'note' and 'on ...' blocks.");
                }
            });
        }

        if (step.Goals.Sum(g => g.Places.Length) > MaxPlaces) Fault(_stepAt[step.Name], ContentCodes.OverLimit, $"a step has {MaxPlaces} places at most.");
        if (step.Goals.Count > MaxGoals) Fault(_stepAt[step.Name], ContentCodes.OverLimit, $"a step has {MaxGoals} goals at most.");
        if (!body.Exists(n => n.Head[0].Is("goal"))) Fault(_stepAt[step.Name], ContentCodes.MissingField, $"the step '{step.Name}' has no goal: the player would not know what to do.");
    }

    /// <summary><c>drop claw from tiger, boar 20% up to 5</c>, and after it <c>tradeable</c> when it is not bound to who finds it, or <c>during feast</c></summary>
    private DropDef Drop(Words w)
    {
        var item = OneItem(w, "dropped");
        w.Need("from");
        var monsters = new List<uint>();
        do
        {
            var monster = w.Next("the name of the monster");
            monsters.AddRange(Known(_monsters, monster, "monster"));
            if (_byLevel.ContainsKey(monster.Text)) throw new ScriptFault(monster, ContentCodes.BadValue, $"'{monster.Text}' is another monster for each level: it can be hunted, and nothing falls from it.");
        }
        while (w.Take(","));
        var percent = w.Number("the chance", 1, 100);
        w.Need("%");
        w.Need("up");
        w.Need("to");
        var most = w.Number("the most he holds", 1, 10_000);
        var tradeable = w.Take("tradeable");
        var during = w.Take("during") ? Known(_periods, w.Next("the name of the period"), "period") : null;
        if (tradeable && during is not null) throw new ScriptFault(w.Last, ContentCodes.BadValue, "what falls 'during' a period is bound to who finds it. An item that everybody may find and trade is a drop of the period itself: Game:Periods:Drops in the options of the realm.");
        w.End();
        return new DropDef([.. monsters.Distinct()], item, percent, most, tradeable) { During = during };
    }

    /// <summary><c>goal wolves: kill 15 wolf "..." | "..."</c>, <c>goal skill: raise skill ...</c>, <c>goal got: count 3 ...</c>, <c>goal talk captain ...</c></summary>
    private void Goal(ScriptStep step, Words w)
    {
        if (w.Peek?.Is("talk") == true && w.After?.Is(":") != true)
        {
            w.Next("talk");
            var person = w.Next("the name of the person");
            var vnum = Known(_npcs, person, "person");
            step.Goals.Add(new ScriptGoal(GoalKind.Talk, null, 1, [], vnum, StepText(w, $"{step.Name}.{step.Goals.Count + 1}.step")));
            return;
        }

        if (w.Peek is { Kind: TokenKind.Word } word && w.After?.Text is not (":" or "was")) throw Unknown(word, ["talk"], "a goal has a name and a colon: goal wolves: kill 10 wolf \"...\" | \"...\".");
        var name = NewName(w, "the goal");
        if (w.Take("was")) Was(w, name.Text, several: true);
        try
        {
            Count(step, w, name);
        }
        catch (ScriptFault)
        {
            // the goal is there all the same, so that the lines that name it are not faults too
            var stub = new ScriptGoal(GoalKind.Count, name.Text, 1, [], [], "");
            step.Goals.Add(stub);
            _goals[name.Text] = (step, stub);
            throw;
        }
    }

    private void Count(ScriptStep step, Words w, Token name)
    {
        w.Need(":");
        var kind = w.Of(TokenKind.Word, "what to do ('kill', 'arrive', 'bring', 'hand', 'buy', 'wear', 'finish duel', 'raise skill' or 'count')");
        ScriptGoal goal;
        switch (kind.Text)
        {
            case "kill":
                var count = w.Number("how many", 1, 10_000);
                var monster = w.Next("the name of the monster");
                goal = new ScriptGoal(GoalKind.Kill, name.Text, count, Known(_monsters, monster, "monster"), [], "") { Levels = _byLevel.GetValueOrDefault(monster.Text) ?? [] };
                if (w.Take("alone")) goal = goal with { Alone = true };
                else if (w.Take("with"))
                {
                    w.Need("party");
                    w.Need("of");
                    goal = goal with { Party = w.Number("the party", 2, Pallasite.API.Game.Party.PartyData.MaxMembers) };
                }

                goal = goal with { Mounted = w.Take("mounted") };

                break;
            case "arrive":
                var spots = new List<string>();
                do spots.Add(Known(_spots, w.Next("the name of the place"), "place")); while (w.Take(","));
                var inOrder = w.Take("in");
                if (inOrder) w.Need("order");
                if (!inOrder && spots.Distinct(StringComparer.Ordinal).Count() != spots.Count) throw new ScriptFault(w.Last, ContentCodes.DuplicateName, "a place is there twice: that is only possible 'in order'.");
                goal = new ScriptGoal(GoalKind.Arrive, name.Text, spots.Count, [], [], "") { Places = [.. spots], InOrder = inOrder, Mounted = w.Take("mounted") };
                break;
            case "bring" or "hand":
                var brought = w.Number("how many", 1, 10_000);
                var item = OneItem(w, "brought");
                w.Need("to");
                goal = new ScriptGoal(kind.Text == "hand" ? GoalKind.Hand : GoalKind.Bring, name.Text, brought, [], Known(_npcs, w.Next("the name of the person"), "person"), "", item);
                break;
            case "buy":
                var bought = w.Peek?.Kind == TokenKind.Word ? 1 : w.Number("how many", 1, 10_000);
                goal = new ScriptGoal(GoalKind.Buy, name.Text, bought, [], [], "", OneItem(w, "bought"));
                break;
            case "wear":
                goal = new ScriptGoal(GoalKind.Wear, name.Text, 1, [], [], "") { Worn = Known(_items, w.Next("the name of the item"), "item") };
                break;
            case "finish":
                w.Need("duel");
                var level = w.Take("level") ? w.Number("the level", 1, 250) : 0;
                var another = w.Take("other");
                if (another) w.Need("account");
                goal = new ScriptGoal(GoalKind.Duel, name.Text, 1, [], [], "") { OtherLevel = level, OtherAccount = another };
                break;
            case "raise":
                w.Need("skill");
                goal = new ScriptGoal(GoalKind.RaiseSkill, name.Text, 1, [], [], "");
                break;
            case "count":
                var most = w.Number("how many", 1, 10_000);
                goal = new ScriptGoal(GoalKind.Count, name.Text, most, [], [], "");
                break;
            default:
                throw Unknown(kind, ["kill", "arrive", "bring", "hand", "buy", "wear", "finish", "raise", "count", "talk"], $"'{kind.Text}' is not something a goal can ask. There are 'kill', 'arrive', 'bring', 'hand', 'buy', 'wear', 'finish duel', 'raise skill', 'count' and 'talk'.");
        }

        goal = goal with { TextKey = StepText(w, name.Text + ".step") };
        step.Goals.Add(goal);
        _goals[name.Text] = (step, goal);
    }

    // ---- the start

    private sealed class StartParts
    {
        public string? From; // "" when it comes by itself
        public bool ByItself;
        public int Min, Max;
        public ScriptText? TooLow, Accept, Refuse, Refused, Rest, Away;
        public bool Repeats, EachTime;
        public string? During;
        public int? Grace;
        public string[] Classes = [], Kingdoms = [], After = [];
        public ScriptValue? When;
        public string[] Reads = [];
        public Act[] Offer = [];
        public Act[]? Accepted;
    }

    internal static readonly string[] StartWords = ["from", "by", "level", "class", "kingdom", "after", "if", "during", "once", "daily", "repeats", "each", "offer", "accept", "refuse", "refused", "on"];
    internal static readonly string[] ClassNames = ["warrior", "ninja", "sura", "shaman", "lycan"], KingdomNames = ["shinsoo", "chunjo", "jinno"], PathNames = ["none", "a", "b"];
    internal static readonly string[] KingdomCases = ["else", .. KingdomNames]; // below the names it is made of

    /// <param name="hunts">The steps of the quest are hunts: each has its own level and its own answers</param>
    private void Start(Node start, StartParts into, bool hunts)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        // who gives it comes first whatever the order of the lines: the offer needs to know who is talking
        foreach (var node in Block(start).OrderBy(n => n.Head[0].Is("from") || n.Head[0].Is("by") || ByUse(n) ? 0 : 1))
        {
            Try(() =>
            {
                var w = new Words(node.Head);
                var first = w.Next("a word");
                if (node.Next is { } next) throw new ScriptFault(next.Head[0], "syntax", $"'{next.Head[0].Text}' does not belong here.");
                if (!StartWords.Contains(first.Text)) throw Unknown(first, StartWords, $"'{first.Text}' cannot stand in 'start'.");
                var use = ByUse(node);
                if (!seen.Add(use ? "use" : first.Text)) throw new ScriptFault(first, ContentCodes.DuplicateName, $"'{(use ? "on use" : first.Text)}' is there twice.{(use ? " Several items stand in one line: on use easy, normal." : "")}");
                if (use || first.Text is not ("offer" or "on")) NoBlock(node);
                if (hunts && first.Text is "level" or "accept" or "on") throw new ScriptFault(first, ContentCodes.BadValue, first.Text == "level" ? "each hunt has a level of its own: take this one out." : "in a quest of hunts the answers are the monsters he may choose, and a choice begins the hunt: take this out.");
                switch (first.Text)
                {
                    case "on" when use:
                        w.Need("use");
                        if (into.From is not null) throw new ScriptFault(first, ContentCodes.BadValue, "a quest comes 'from' somebody, 'by itself' or 'on use' of an item: only one of them.");
                        into.From = "";
                        do Begins(w.Next("the name of the item")); while (w.Take(","));
                        break;
                    case "by":
                        w.Need("itself");
                        if (seen.Contains("use")) throw new ScriptFault(first, ContentCodes.BadValue, "a quest comes 'from' somebody, 'by itself' or 'on use' of an item: only one of them.");
                        if (seen.Contains("from")) throw new ScriptFault(first, ContentCodes.BadValue, "a quest comes 'from' somebody or 'by itself', not both.");
                        (into.From, into.ByItself) = ("", true);
                        break;
                    case "from" when seen.Contains("use"):
                        throw new ScriptFault(first, ContentCodes.BadValue, "a quest comes 'from' somebody, 'by itself' or 'on use' of an item: only one of them.");
                    case "from" when into.ByItself:
                        throw new ScriptFault(first, ContentCodes.BadValue, "a quest comes 'from' somebody or 'by itself', not both.");
                    case "from":
                        var npc = w.Next("the name of the person");
                        Known(_npcs, npc, "person");
                        into.From = npc.Text;
                        break;
                    case "level":
                        into.Min = w.Number("the level", 1, 250);
                        if (w.Take("to")) into.Max = w.Number("the highest level", into.Min, 250);
                        if (into.ByItself && w.Peek is { } low && low.Is("otherwise")) throw new ScriptFault(low, "no_talk", "nobody says it: a quest that comes by itself is not there below its level.");
                        if (w.Take("otherwise")) into.TooLow = Speech(w);
                        break;
                    case "class": into.Classes = OneOf(w, ClassNames, "class"); break;
                    case "kingdom": into.Kingdoms = OneOf(w, KingdomNames, "kingdom"); break;
                    case "after":
                        var after = new List<string>();
                        do after.Add(w.Of(TokenKind.Word, "the id of a quest").Text); while (w.Take(","));
                        into.After = [.. after];
                        _places["/start/after"] = ScriptReader.Place(first.Line, first.Column);
                        break;
                    case "if":
                        _reads.Clear();
                        into.When = Condition(w, new Context(null));
                        into.Reads = [.. _reads];
                        break;
                    case "during":
                        into.During = Known(_periods, w.Next("the name of the period"), "period");
                        if (w.Take("and"))
                        {
                            into.Grace = Duration(w);
                            w.Need("after");
                        }

                        if (into.ByItself && w.Peek is { } away && away.Is("otherwise")) throw new ScriptFault(away, "no_talk", "nobody says it: a quest that comes by itself is not there outside its period.");
                        if (w.Take("otherwise")) into.Away = Speech(w);
                        break;
                    case "once" or "daily" or "repeats" or "each":
                        if (seen.Count(s => s is "once" or "daily" or "repeats" or "each") > 1) throw new ScriptFault(first, ContentCodes.BadValue, "a quest is done 'once', 'daily', 'each time' or it 'repeats': only one of them.");
                        if (first.Text == "each")
                        {
                            w.Need("time");
                            if (hunts) throw new ScriptFault(first, ContentCodes.BadValue, "a row of hunts is done once: it cannot be 'each time'.");
                            into.EachTime = true;
                            if (into.ByItself && w.Peek is { } unsaid) throw new ScriptFault(unsaid, "no_talk", "nobody says it: a quest that comes by itself is not there until the next time.");
                            if (w.Peek is not null) into.Rest = Speech(w);
                            break;
                        }

                        if (into.ByItself && first.Text != "once") throw new ScriptFault(first, ContentCodes.BadValue, $"a quest that comes by itself is done once: it cannot be '{first.Text}'.");
                        into.Repeats = first.Text == "repeats";
                        if (first.Text == "daily") into.Rest = Speech(w);
                        break;
                    case "accept": into.Accept = Text(w, TextUse.Option); break;
                    case "refuse": into.Refuse = Text(w, TextUse.Option); break;
                    case "refused": into.Refused = Speech(w); break;
                    case "offer": into.Offer = Acts(Block(node), new Context(null) { Person = into.From, Offer = true });
                        if (Ends(into.Offer)) Fault(first, "dead_end", "the offer always ends in 'stop', so nobody can ever accept the quest.");
                        break;
                    case "on":
                        w.Need("accept");
                        if (seen.Contains("use")) throw new ScriptFault(first, ContentCodes.BadValue, "a quest that begins with an item enters its first step, in the write that takes the item: 'on accept' has no place in it.");
                        into.Accepted = Acts(Block(node), new Context(null) { Person = into.From, Accept = true });
                        if (!Moves(into.Accepted)) Fault(first, "dead_end", "'on accept' must enter a step whatever happens: end it with 'go', or with 'go start' when he may not begin.");
                        break;
                }

                w.End();
            });
        }

        if (into.From is null && !seen.Contains("from")) Fault(start.Head[0], ContentCodes.MissingField, "'start' does not say who gives the quest: from captain. Write 'by itself' when nobody does.");
        if (hunts && (into.From is { Length: > 0 } || seen.Contains("use"))) Fault(start.Head[0], ContentCodes.BadValue, "a quest of hunts comes by itself: write 'by itself' in 'start'.");
        if (into.EachTime && !seen.Contains("during")) Fault(start.Head[0], ContentCodes.MissingField, "'each time' needs a period: write 'during' and its name too.");
        if (seen.Contains("use") && !seen.Contains("offer"))
        {
            if (into.Accept is not null || into.Refuse is not null || into.Refused is not null) Fault(start.Head[0], "never_used", "without an 'offer' the item begins the quest at once and nothing is asked: take 'accept', 'refuse' and 'refused' out, or write an 'offer'.");
        }
        else if (!seen.Contains("offer")) Fault(start.Head[0], ContentCodes.MissingField, "'start' has no 'offer': what is said before the player accepts.");
    }

    private static bool ByUse(Node node) => node.Head is [var on, var use, ..] && on.Is("on") && use.Is("use");

    /// <summary><c>on use book</c> in the <c>start</c></summary>
    private void Begins(Token name)
    {
        var item = OneItemOf(name, "used");
        if (_uses.Exists(u => u.Item == item)) throw new ScriptFault(name, ContentCodes.DuplicateName, $"'{name.Text}' is there twice.");
        if (_taken.Add(item)) _places[$"/takes/{item}"] = ScriptReader.Place(name.Line, name.Column);
        _uses.Add(new ScriptUse(item, name.Text, []) { Begins = true });
    }

    private static string[] OneOf(Words w, string[] names, string what)
    {
        var all = new List<string>();
        do
        {
            var t = w.Of(TokenKind.Word, $"a {what}");
            if (!names.Contains(t.Text)) throw Unknown(t, names, $"there is no {what} '{t.Text}'. There are {string.Join(", ", names)}.");
            all.Add(t.Text);
        }
        while (w.Take(","));
        return [.. all];
    }

    // ---- what the rest of the server sees: what the checks of a realm and of a folder ask

    /// <summary>A person of several numbers is one name for each here: <c>guardian</c>, <c>guardian/1</c>, ...</summary>
    private static string NumberOf(string person, int i) => i == 0 ? person : $"{person}/{i}";

    private QuestDefinition Definition(ScriptDefinition s, string hash) => new()
    {
        Id = s.Id, Source = _file, Hash = hash, Script = s, Places = _places,
        Npcs = _npcs.SelectMany(n => n.Value.Select((vnum, i) => KeyValuePair.Create(NumberOf(n.Key, i), vnum))).ToDictionary(StringComparer.Ordinal),
        Start = new StartDef([.. s.Names.GetValueOrDefault(s.From, []).Select((_, i) => NumberOf(s.From, i))], s.MinLevel, s.MaxLevel, s.After, s.Rounds),
        TextKeys = [.. _keysOnly],
        KillIds = [.. s.Steps.SelectMany(x => x.Goals).SelectMany(g => g.Monsters)],
    };

    /// <summary>The player is in another step, or at the end, whatever way he takes</summary>
    private static bool Moves(Act[] acts) => acts.Any(a => a switch
    {
        GoAct => true,
        PayAct pay => pay.Finishes || pay.Go >= 0,
        IfAct i => Moves(i.Then) && Moves(i.Else),
        _ => false,
    });
}
