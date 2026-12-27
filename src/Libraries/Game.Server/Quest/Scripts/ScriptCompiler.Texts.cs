using Pallasite.Networking;
using Pallasite.Game.Content;

namespace Pallasite.Game.Quest.Scripts;

internal sealed partial class ScriptCompiler
{
    /// <summary>Where a text is shown: it has room for so many letters there</summary>
    private enum TextUse { Talk, Letter, Title, Counter, Option, Step, Notice }

    private static (int Max, string What, string Suffix) RoomOf(TextUse use) => use switch
    {
        TextUse.Title => (QuestTexts.TitleMax, "A title", ""),
        TextUse.Counter => (QuestTexts.CounterMax, "A counter", ""),
        TextUse.Option => (QuestTexts.OptionMax, "An option", ".option"),
        TextUse.Step => (QuestTexts.StepMax, "A line of the panel", ".step"),
        TextUse.Notice => (QuestTexts.NoticeMax, "A notice", ""),
        TextUse.Letter => (QuestTexts.LetterMax, "A letter", ""),
        _ => (QuestTexts.TalkMax, "A text of a talk", ""),
    };

    private readonly Dictionary<string, TextPair> _texts = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Token> _keyAt = new(StringComparer.Ordinal);
    private readonly HashSet<string> _keysOnly = new(StringComparer.Ordinal); // keys the script names and the texts file must have
    private readonly Dictionary<string, (ScriptText Text, Token At)> _named = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (int Pt, int En)> _length = new(StringComparer.Ordinal); // as shown, at the most

    [System.Text.RegularExpressions.GeneratedRegex(@"^l\d+\.\d+(\.[a-z]+)?$", System.Text.RegularExpressions.RegexOptions.CultureInvariant)]
    private static partial System.Text.RegularExpressions.Regex PositionKey();

    /// <summary>
    /// The key of a text that has no name is its line and column, so it changes with the next line somebody writes above it: nothing outside the script may use it.
    /// <c>@key</c> is a name, and so are the title, the counter, a letter, a goal and a <c>text</c>
    /// </summary>
    internal static bool IsPositionKey(string key) => PositionKey().IsMatch(key);

    private ScriptText Speech(Words w) => Text(w, TextUse.Talk);

    /// <summary>The text of a goal or of the way back: it names nothing that changes, and its key ends in <c>.step</c></summary>
    private string StepText(Words w, string? key = null)
    {
        var at = w.Peek;
        var text = Text(w, TextUse.Step, key);
        w.End();
        if (text.Args.Length > 0 || text.ByClass is not null || text.ByKingdom is not null) throw new ScriptFault(at, ContentCodes.BadValue, "a line of the panel cannot hold a variable: the panel shows the count itself.");
        if (!text.Key.EndsWith(".step", StringComparison.Ordinal)) throw new ScriptFault(at, "bad_name", "the key of a line of the panel ends in '.step'.");
        return text.Key;
    }

    /// <summary>A text whose key the server knows (the title, the counter, the letter of a step)</summary>
    private void FixedText(Words w, string key, TextUse use)
    {
        var at = w.Peek;
        if (at is { Kind: TokenKind.Key }) throw new ScriptFault(at, "bad_name", $"this text has its key already: '{key}'.");
        var text = Text(w, use, key);
        w.End();
        if (text.Key != key || text.Args.Length > 0) throw new ScriptFault(at, ContentCodes.BadValue, "write the text itself here, with no variable.");
    }

    private TextPair TitleOf(Words w)
    {
        FixedText(w, "title", TextUse.Title);
        return _texts["title"];
    }

    /// <summary><c>text wait = "..." | "..."</c>, <c>text first = by class { warrior "..." | "..." }</c>, <c>text village = by kingdom { shinsoo "..." | "..." else ... }</c></summary>
    private void NamedText(Words w, Node node)
    {
        var name = NewName(w, "the text");
        w.Need("=");
        if (!w.Take("by"))
        {
            NoBlock(node);
            _named[name.Text] = (Text(w, TextUse.Talk, name.Text), name);
            w.End();
            return;
        }

        ScriptText One(Words words, string of) => Text(words, TextUse.Talk, $"{name.Text}.{of}");
        _named[name.Text] = (w.Take("kingdom")
            ? new ScriptText(name.Text, []) { ByKingdom = Each(w, node, name, One, KingdomCases, "kingdom") }
            : new ScriptText(name.Text, [], ByClass(w, node, name, One)), name);
    }

    /// <summary>A text where one is wanted: <c>"pt" | "en"</c>, with its key before it or not, a key alone, or the name of a text</summary>
    private ScriptText Text(Words w, TextUse use, string? key = null)
    {
        var first = w.Next("a text (\"português\" | \"english\")");
        if (first.Kind == TokenKind.Word)
        {
            if (!_named.TryGetValue(first.Text, out var named))
            {
                throw Unknown(first, _named.Keys, _names.ContainsKey(first.Text) ? $"'{first.Text}' is not a text." : $"there is no text called '{first.Text}' in this quest.");
            }

            Room(named.Text, use, first);
            return named.Text;
        }

        var given = first.Kind == TokenKind.Key ? first : null;
        if (given is not null)
        {
            if (IsPositionKey(given.Text)) throw new ScriptFault(given, "bad_name", "keys such as 'l12.5' are the ones the server gives to the texts that have none.");
            if (given.Text.Length > QuestTexts.KeyMax) throw new ScriptFault(given, "bad_name", $"a key has {QuestTexts.KeyMax} letters at most.");
            if (w.Peek?.Kind != TokenKind.Text)
            {
                if (!_texts.ContainsKey(given.Text)) _keysOnly.Add(given.Text); // the texts file of the quest has it: checked when both are there
                return new ScriptText(given.Text, []);
            }

            first = w.Next("the text");
        }

        if (first.Kind != TokenKind.Text) throw new ScriptFault(first, "syntax", "a text should stand here: \"português\" | \"english\".");
        if (w.Peek?.Is("|") != true) throw new ScriptFault(first, "syntax", "the English text is missing: \"português\" | \"english\".");
        w.Need("|");
        var second = w.Of(TokenKind.Text, "the English text");
        return Pair(first, second, given?.Text ?? key ?? $"l{first.Line}.{first.Column}{RoomOf(use).Suffix}", use);
    }

    private ScriptText Pair(Token pt, Token en, string key, TextUse use)
    {
        if (pt.Scope is not null) Spend(8 + (pt.Text.Length + en.Text.Length) / 4, pt); // a text in a piece may hold another, and that one another
        var args = new List<(string Name, ScriptArg Arg)>();
        var (ptTemplate, ptNames, ptMarks, _) = Template(pt, args);
        var (enTemplate, enNames, enMarks, enBare) = Template(en, args);
        foreach (var name in ptNames.Except(enNames)) throw new ScriptFault(en, ContentCodes.BadValue, $"the English text does not have '{{{name}}}', which the Portuguese one has.");
        foreach (var name in enNames.Except(ptNames)) throw new ScriptFault(pt, ContentCodes.BadValue, $"the Portuguese text does not have '{{{name}}}', which the English one has.");
        var text = new ScriptText(key, [.. args.Select(a => a.Arg)]);
        var pair = new TextPair(ptTemplate, enTemplate);
        if (_texts.TryGetValue(key, out var there) && there != pair) throw new ScriptFault(pt, ContentCodes.DuplicateName, $"the key '{key}' is already another text's, on line {_keyAt[key].Line}.");
        _texts[key] = pair;
        _keyAt[key] = pt;
        foreach (var at in new[] { pt, en })
        {
            if (PluralBeforeAName().Match(at.Text) is { Success: true } plural)
                Fault(at, "plural", $"'{plural.Groups[1].Value}' stands before a name of the game, and those are for one. Write your own words: {{{plural.Groups[2].Value}|...}}.", warning: true);
        }

        foreach (var (kind, name) in enBare) Bare(en, kind, name);
        foreach (var mark in ptMarks.Except(enMarks)) Fault(en, "one_language", $"the English text does not have {mark}, which the Portuguese one has. Is it on purpose?", warning: true);
        foreach (var mark in enMarks.Except(ptMarks)) Fault(pt, "one_language", $"the Portuguese text does not have {mark}, which the English one has. Is it on purpose?", warning: true);
        _length[key] = (Shown(pt, ptTemplate, "Portuguese", text.Args, 0), Shown(en, enTemplate, "English", text.Args, 1));
        Room(text, use, pt, en);
        return text;
    }

    /// <summary>A name of the game with no words of its own in an English text: the check says what it shows, when it has the data</summary>
    private void Bare(Token en, string kind, string name)
    {
        var (of, numbers) = kind switch
        {
            "item" => (MarkKind.Item, _items[name]),
            "npc" => (MarkKind.Npc, _npcs[name]),
            _ when _byLevel.TryGetValue(name, out var levels) => (MarkKind.Monster, levels[0].Words is null ? levels[0].Monsters : []),
            _ => (MarkKind.Monster, _monsters[name]),
        };
        var pointer = $"/bare/{kind}:{name}"; // said once in a quest, however often it stands there
        if (numbers.Length > 0 && _places.TryAdd(pointer, ScriptReader.Place(en.Line, en.Column))) _bare.Add(new ScriptBareName(of, numbers[0], $"{kind}:{name}", pointer, _byLevel.ContainsKey(name) && kind == "monster"));
    }

    [System.Text.RegularExpressions.GeneratedRegex(@"(?<!\p{L})(os|as|uns|umas|dos|das|nos|nas|aos|às|pelos|pelas|estes|estas|esses|essas|aqueles|aquelas|these|those|many|several)\s+\*?\{((?:monster|item|npc):[^}|]+)\}",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant)]
    private static partial System.Text.RegularExpressions.Regex PluralBeforeAName();

    /// <summary>The text must fit where it is shown; the fault stands where the text is written, or where it is used when it has a name</summary>
    private void Room(ScriptText text, TextUse use, Token pt, Token? en = null)
    {
        var (max, what, _) = RoomOf(use);
        foreach (var one in text.All)
        {
            var (p, e) = _length.GetValueOrDefault(one.Key);
            if (p > max) Fault(pt, "text_too_long", $"the Portuguese text is {p} letters long. {what} has room for {max}.");
            if (e > max) Fault(en ?? pt, "text_too_long", $"the English text is {e} letters long. {what} has room for {max}.");
        }
    }

    /// <summary>How many letters it shows, at the most, after what no text may hold was refused</summary>
    private int Shown(Token at, string template, string language, ScriptArg[] args, int side)
    {
        if (string.IsNullOrWhiteSpace(template)) throw new ScriptFault(at, ContentCodes.MissingField, $"the {language} text is empty.");
        var errors = new List<string>();
        if (QuestMarks.Parse(template, errors) is not { } pieces) throw new ScriptFault(at, ContentCodes.BadValue, $"the {language} text: {errors[0]}");
        var shown = QuestMarks.RenderPlain(pieces, NoNames.One, [.. args.Select((a, i) => a.Words is { } w ? $"{w.One} {w.Many}" : $"{{{i}}}")]);
        if (shown.IndexOfAny(['[', ']', ';', '|']) >= 0) throw new ScriptFault(at, ContentCodes.BadValue, $"the {language} text has one of [ ] ; | which the client cannot show.");
        if (QuestTexts.NamesACommand(shown)) throw new ScriptFault(at, ContentCodes.BadValue, $"the {language} text names a command. A player does everything through the interface.");
        if (SerializerExtensions.FirstUnwritable(shown) is var bad and >= 0) throw new ScriptFault(at, ContentCodes.BadValue, $"the {language} text has the sign '{shown[bad]}', which the client cannot show.");
        var length = QuestMarks.ShownLength(pieces, new Dictionary<MarkKind, int>());
        foreach (var piece in pieces)
        {
            // a number counts as 3 letters, another text as what it is
            if (piece.Kind == PieceKind.Arg && int.Parse(piece.Arg, System.Globalization.CultureInfo.InvariantCulture) is var i && i < args.Length && args[i].Text is { } inner)
                length += Longest(inner) - 3;
            else if (piece.Kind == PieceKind.Arg && int.Parse(piece.Arg, System.Globalization.CultureInfo.InvariantCulture) is var c && c < args.Length && args[c].Words is { } choice)
                length += Math.Max(choice.One.Length, choice.Many.Length) - 3;
            else if (piece.Kind == PieceKind.Arg && int.Parse(piece.Arg, System.Globalization.CultureInfo.InvariantCulture) is var l && l < args.Length && args[l].Levels is { } levels)
                length += levels.Max(e => e.Words is { } words ? Longest(words) : e.Monsters.Length * (24 + 4)) - 3; // 24 letters for a name, 4 for " or "
            else if (piece.Kind == PieceKind.Arg && int.Parse(piece.Arg, System.Globalization.CultureInfo.InvariantCulture) is var n && n < args.Length && (args[n].Item is not null || args[n].Skill))
                length += 21; // the name of an item or a skill counts as 24 letters, as in QuestMarks.ShownLength
            else if (piece.Kind == PieceKind.Arg && int.Parse(piece.Arg, System.Globalization.CultureInfo.InvariantCulture) is var t && t < args.Length && args[t].Until is not null)
                length += 10; // "1439 h 59 min"
        }

        return length;

        int Longest(ScriptText text) => text.All.Max(t => side == 0 ? _length.GetValueOrDefault(t.Key).Pt : _length.GetValueOrDefault(t.Key).En);
    }

    private sealed class NoNames : IMarkNames
    {
        public static readonly NoNames One = new();

        public string? NameOf(MarkKind kind, string arg) => null;

        public uint IdOf(MarkKind kind, string arg) => 0;
    }

    /// <summary>
    /// The text as the server keeps it: the names of the script in its marks become numbers (<c>{item:claw}</c> is <c>{item:30028}</c>), and what changes becomes
    /// <c>{0}</c>, <c>{1}</c>... of <paramref name="args"/>
    /// </summary>
    private (string Template, HashSet<string> Names, HashSet<string> Marks, List<(string Kind, string Name)> Bare) Template(Token token, List<(string Name, ScriptArg Arg)> args)
    {
        var text = token.Text;
        var into = new System.Text.StringBuilder(text.Length);
        var names = new HashSet<string>(StringComparer.Ordinal);
        var marks = new HashSet<string>(StringComparer.Ordinal); // what is not a name of its own: items, monsters, persons, keys, counts, strong
        var bare = new List<(string, string)>(); // the names of the game with no words of their own, known by then
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] != '{' || i + 1 < text.Length && text[i + 1] == '{')
            {
                into.Append(text[i]);
                if (text[i] == '*') marks.Add("*strong*");
                if (text[i] == '{') into.Append(text[++i]);
                continue;
            }

            var close = text.IndexOf('}', i);
            if (close < 0) throw new ScriptFault(token, ContentCodes.BadValue, "a '{' of the text is never closed.");
            var body = text[(i + 1)..close];
            var at = token with { Column = token.Column + 1 + i, Text = body };
            i = close;
            if (body is "|" or "*" or "p")
            {
                into.Append('{').Append(body).Append('}');
                continue;
            }

            var colon = body.IndexOf(':', StringComparison.Ordinal);
            if (colon < 0)
            {
                var split = body.IndexOf('|', StringComparison.Ordinal);
                if (split < 0) Place(body, ArgOf(at, body, token.Scope));
                else Choose(at, ArgOf(at with { Text = body[..split] }, body[..split], token.Scope), body[(split + 1)..]);
                continue;
            }

            var (kind, rest) = (body[..colon], body[(colon + 1)..]);
            var bar = rest.IndexOf('|', StringComparison.Ordinal);
            var (name, words) = bar < 0 ? (rest, "") : (rest[..bar], rest[bar..]);
            // in a piece the name may be what it was given: that is another one at each call and the text is one, so it goes in as what changes
            var scoped = token.Scope?.Given.TryGetValue(name, out var given) == true && given is [{ Kind: TokenKind.Word }];
            var word = scoped ? token.Scope!.Given[name][0] : at with { Text = name, Kind = TokenKind.Word };
            if (kind is not ("left" or "count")) marks.Add($"{{{kind}:{name}}}");
            switch (kind)
            {
                case "item" when Known(_items, word, "item") is var each && (each.Length > 1 || scoped && words.Length == 0):
                    names.Add($"item:{name}");
                    if (words.Length > 0) into.Append(words[1..]); // one word for the item of every class: "armour"
                    else Place(body, new ScriptArg(null, null) { Item = each });
                    break;
                case "item": into.Append(System.Globalization.CultureInfo.InvariantCulture, $"{{item:{Known(_items, word, "item")[0]}{words}}}"); break;
                case "monster" when _byLevel.TryGetValue(name, out var levels):
                    if (words.Length > 0) throw new ScriptFault(at, ContentCodes.BadValue, $"'{name}' is another monster for each level. Write your words at the end of each line of its 'by level', and {{monster:{name}}} here.");
                    Place(body, new ScriptArg(null, null) { Levels = levels });
                    break;
                case "monster": into.Append(System.Globalization.CultureInfo.InvariantCulture, $"{{monster:{Known(_monsters, word, "monster")[0]}{words}}}"); break;
                case "npc":
                    var person = Known(_npcs, word, "person")[0];
                    if (words.Length > 0) into.Append('{').Append(body).Append('}');
                    else into.Append(System.Globalization.CultureInfo.InvariantCulture, $"{{npc:{person}}}"); // the game's own name for him
                    break;
                case "key": into.Append('{').Append(body).Append('}'); break;
                case "count":
                    if (bar >= 0) throw new ScriptFault(at, ContentCodes.BadValue, $"{{count:{name}}} takes no words: it is always the same number, so write the word beside it.");
                    var most = Known(_goals, word, "goal").Goal.Count;
                    if (scoped) Place(body, new ScriptArg((_, _) => most, null));
                    else into.Append(most);
                    break;
                case "left" when _saved.TryGetValue(word.Text, out var moment) && moment.Time:
                    if (bar >= 0) throw new ScriptFault(at, ContentCodes.BadValue, $"{{left:{name}}} takes no words: it is a time, such as '1 h 5 min'.");
                    Place(body, new ScriptArg(null, null) { Until = (q, run) => run?.Get(moment.Name) ?? q.State.GetFlag(moment.Name) });
                    break;
                case "left" when _periods.TryGetValue(word.Text, out var period):
                    if (bar >= 0) throw new ScriptFault(at, ContentCodes.BadValue, $"{{left:{name}}} takes no words: it is a time, such as '1 h 5 min'.");
                    Place(body, new ScriptArg(null, null) { Until = (q, run) => q.IsOn(period, run?.Now) ? q.PeriodOf(period).End : 0 });
                    break;
                case "left":
                    var (_, goal) = Known(_goals, word, "goal");
                    var left = new ScriptArg((q, _) => Math.Max(0, goal.Count - ScriptQuest.DoneOf(q, null, goal)), null);
                    if (bar < 0) Place(body, left);
                    else Choose(at, left, words[1..]);
                    break;
                default: throw new ScriptFault(at, "unknown_name", $"'{{{kind}:...}}' is not a mark. There are item, monster, npc, key, count and left.");
            }

            if (bar < 0 && !scoped && kind is ("item" or "monster" or "npc")) bare.Add((kind, name));
        }

        return (into.ToString(), names, marks, bare);

        // one language may need a word for 1 where the other does not, so it is not looked for in both
        void Choose(Token at, ScriptArg count, string words)
        {
            if (count.Number is null) throw new ScriptFault(at, ContentCodes.BadValue, "only a number chooses between two words: {left:wolves|wolf|wolves}.");
            if (words.Split('|') is not [{ Length: > 0 and <= QuestMarks.MaxWords } one, { Length: > 0 and <= QuestMarks.MaxWords } many])
                throw new ScriptFault(at, ContentCodes.BadValue, $"after the count come two words, for 1 and for all others: {{left:wolves|wolf|wolves}}. Each has 1 to {QuestMarks.MaxWords} letters.");
            Place(at.Text, count with { Words = (one, many) }, both: false);
        }

        void Place(string name, ScriptArg arg, bool both = true)
        {
            var index = args.FindIndex(a => a.Name == name);
            if (index < 0)
            {
                index = args.Count;
                args.Add((name, arg with { Name = name }));
            }

            if (both) names.Add(name);
            into.Append('{').Append(index).Append('}');
        }
    }

    /// <summary><c>{name}</c> of a text: what a piece was given under that name, a variable, the count of a goal, or a text</summary>
    private ScriptArg ArgOf(Token at, string name, ScriptScope? scope)
    {
        if (scope?.Given.TryGetValue(name, out var given) == true)
        {
            // worked out once for the call, however often its texts say it: four texts in each of four texts, eight deep, are 65 thousand otherwise
            return scope.Known.TryGetValue(name, out var known) ? known : scope.Known[name] = Worked(given);
        }

        ScriptArg Worked(List<Token> given)
        {
            if (given is [{ Kind: TokenKind.Number } number]) return int.TryParse(number.Text, out var n) ? new ScriptArg((_, _) => n, null) : throw new ScriptFault(at, ContentCodes.OverLimit, "this number is too big.");
            if (given is [{ Kind: TokenKind.Word } word]) return ArgOf(word, word.Text, null);
            var words = new Words(given);
            var text = Text(words, TextUse.Talk); // how long it may be is a question for the place that shows it
            words.End();
            return new ScriptArg(null, text);
        }

        if (_named.TryGetValue(name, out var named)) return new ScriptArg(null, named.Text);
        if (_saved.TryGetValue(name, out var variable))
        {
            if (variable.Time) throw new ScriptFault(at, ContentCodes.BadValue, $"'{name}' is a moment. Say how long it is until then: {{left:{name}}}.");
            if (variable.Words is not null) throw new ScriptFault(at, ContentCodes.BadValue, $"'{name}' is not a number. Say it with 'if {name} ...' and a line for each.");
            if (variable.Yang) return new ScriptArg((q, run) => run?.GivenBack is var (of, back) && of == name ? back : q.State.GetFlag(name), null);
            return new ScriptArg((q, run) => run?.Get(name) ?? q.State.GetFlag(name), null);
        }

        if (name is "skill" or "skill_grade" or "training_cost")
        {
            if (!_skill && !_goals.ContainsKey(name)) throw new ScriptFault(at, ContentCodes.MissingField, NoSkill);
            if (_skill) return name == "skill" ? new ScriptArg(null, null) { Skill = true } : new ScriptArg(name == "skill_grade" ? (q, run) => q.GradeOf(run) : (_, run) => run?.Skill?.Cost?.Need ?? 0, null);
        }

        if (name == "horse_level") return new ScriptArg((q, _) => q.Player.Player.HorseLevel, null);
        if (_goals.TryGetValue(name, out var goal)) return new ScriptArg((q, run) => ScriptQuest.DoneOf(q, run, goal.Goal), null);
        throw Unknown(at with { Text = name }, _named.Keys.Concat(_saved.Keys).Concat(_goals.Keys), $"'{{{ContentText.Clean(name, 24)}}}': there is no text, variable or goal with this name.");
    }
}
