using Pallasite.Game.Content;

namespace Pallasite.Game.Quest.Scripts;

internal enum TokenKind { Word, Number, Text, Key, Mark, Comment }

/// <summary>One piece of a line. <see cref="Text"/> is what it means (a text without its quotes), <see cref="Raw"/> what the file has</summary>
/// <param name="Scope">Set when a piece of the script is copied to where it is called: the names its texts may use</param>
internal sealed record Token(TokenKind Kind, string Text, string Raw, int Line, int Column, ScriptScope? Scope = null)
{
    public bool Is(string text) => Kind is TokenKind.Word or TokenKind.Mark && Text == text;
}

/// <summary>The names a called piece was given, each for the words that stand in its place</summary>
internal sealed class ScriptScope(IReadOnlyDictionary<string, List<Token>> given)
{
    public IReadOnlyDictionary<string, List<Token>> Given { get; } = given;

    /// <summary>What the names were found to be in a text</summary>
    public Dictionary<string, ScriptArg> Known { get; } = new(StringComparer.Ordinal);
}

/// <summary>A line of the script, the block it opens, and what follows the closing brace of that block (<c>else</c>, <c>otherwise</c>)</summary>
internal sealed class Node(List<Token> head)
{
    public List<Token> Head { get; } = head;
    public List<Node>? Body { get; set; }
    public Node? Next { get; set; }
}

/// <summary>A fault of the statement that is being read: it is reported where it stands and the reading goes on at the next one</summary>
#pragma warning disable CA1064 // it never leaves the compiler
internal sealed class ScriptFault(Token? at, string code, string message) : Exception(message)
{
    public Token? At { get; } = at;
    public string Code { get; } = code;
}
#pragma warning restore CA1064

/// <summary>
/// The first half of reading a script (docs/design/quests/quest-language.md, 2): text to words, words to lines, lines to blocks. Nothing here knows what a
/// word means. It never throws and never recurses, whatever the file holds
/// </summary>
internal static class ScriptReader
{
    public const int MaxDepth = 8, MaxName = 24;

    private static readonly string[] TopWords = ["step", "start", "piece", "hunt"];

    /// <summary>Where a fault is, as it stands after the name of the file</summary>
    public static string Place(int line, int column) => $", line {line}, column {column}";

    public static bool IsWordStart(char c) => c is (>= 'a' and <= 'z') or '_';

    private static bool IsWord(char c) => IsWordStart(c) || c is >= '0' and <= '9';

    /// <summary>The lines of the file as lists of words, one list for each line of the file (an empty list for an empty line)</summary>
    public static List<List<Token>> Lines(string text, Action<int, int, string> fault)
    {
        ArgumentNullException.ThrowIfNull(text);
        var lines = new List<List<Token>>();
        var number = 0;
        foreach (var raw in text.Split('\n'))
        {
            number++;
            var line = raw.TrimEnd('\r');
            (int Column, string Message)? first = null; // one fault for a line: what follows it on the line comes from it
            var quote = -1;
            var tokens = new List<Token>();
            lines.Add(tokens);
            void Bad(int column, string message) => first ??= (column, message);
            for (var i = 0; i < line.Length;)
            {
                var c = line[i];
                var from = i;
                if (c is ' ' or '\t') { i++; continue; }
                Token Make(TokenKind kind, string? meaning = null) => new(kind, meaning ?? line[from..i], line[from..i], number, from + 1);
                if (c == '/' && i + 1 < line.Length && line[i + 1] == '/')
                {
                    i = line.Length;
                    tokens.Add(Make(TokenKind.Comment, line[from..].TrimEnd()));
                }
                else if (c == '"')
                {
                    i++;
                    if (quote < 0) quote = from;
                    var meaning = new System.Text.StringBuilder();
                    while (i < line.Length && line[i] != '"')
                    {
                        if (line[i] == '\\' && i + 1 < line.Length && line[i + 1] is '"' or '\\') i++;
                        meaning.Append(line[i++]);
                    }

                    if (i >= line.Length)
                    {
                        first = (quote + 1, "a quote (\") is missing on this line."); // with one missing, inside and outside have changed places since the first
                        tokens.Add(Make(TokenKind.Text, meaning.ToString()));
                        break;
                    }

                    i++;
                    tokens.Add(Make(TokenKind.Text, meaning.ToString()));
                }
                else if (c == '@')
                {
                    i++;
                    while (i < line.Length && (IsWord(line[i]) || line[i] == '.')) i++;
                    if (i == from + 1) Bad(from + 1, "after '@' comes the key of a text, such as @captain.1.");
                    else tokens.Add(Make(TokenKind.Key, line[(from + 1)..i]));
                }
                else if (IsWordStart(c))
                {
                    while (i < line.Length && IsWord(line[i])) i++;
                    tokens.Add(Make(TokenKind.Word));
                }
                else if (c is >= '0' and <= '9')
                {
                    while (i < line.Length && line[i] is >= '0' and <= '9') i++;
                    if (i < line.Length && (IsWordStart(line[i]) || char.IsLetter(line[i]))) Bad(i + 1, "leave a space between the number and the word.");
                    tokens.Add(Make(TokenKind.Number));
                }
                else if (c is '<' or '>')
                {
                    i += i + 1 < line.Length && line[i + 1] == '=' ? 2 : 1;
                    tokens.Add(Make(TokenKind.Mark));
                }
                else if (c is '{' or '}' or '(' or ')' or '|' or ':' or ',' or '=' or '%' or '+')
                {
                    i++;
                    tokens.Add(Make(TokenKind.Mark));
                }
                else
                {
                    if (c is '\u201C' or '\u201D' or '\u00AB' or '\u00BB') Bad(from + 1, "write texts between straight quotes: \"...\".");
                    else if (c is >= 'A' and <= 'Z') Bad(from + 1, "names and words are written in small letters.");
                    else if (c == ';') Bad(from + 1, "a line does not end in ';'.");
                    else if (c == '.' && from > 0 && char.IsAsciiDigit(line[from - 1]) && i + 1 < line.Length && char.IsAsciiDigit(line[i + 1])) Bad(from + 1, "a number has no dots: write 35000, not 35.000.");
                    else if (char.IsLetter(c)) Bad(from + 1, $"names and words have no accents: '{c}' cannot stand here. They have the letters a to z, digits and '_'.");
                    else Bad(from + 1, "this sign has no meaning here.");
                    i++;
                    while (i < line.Length && (char.IsLetterOrDigit(line[i]) || line[i] == '_')) i++; // the rest of the same word is not another fault
                }
            }

            if (first is { } bad) fault(number, bad.Column, bad.Message);
        }

        return lines;
    }

    /// <summary>The tree of the file: the lines, joined where one goes on (after <c>|</c> or a comma), each with its block</summary>
    /// <param name="lines">The words of each line</param>
    /// <param name="fault">Where the faults go. Of the braces only the first is told: the others follow from it</param>
    /// <param name="broken">The braces do not match, so what stands inside what is a guess</param>
    public static List<Node> Tree(List<List<Token>> lines, Action<Token, string> fault, out bool broken)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var root = new List<Node>();
        var open = new Stack<(Node Node, List<Node> Around, Token Brace, int Column)>();
        var unmatched = false;
        Token? suspect = null; // the first block whose '}' stands under another column than the line that opened it: most likely its own '}' is the one that is missing
        var into = root;
        List<Token>? going = null;
        foreach (var raw in lines)
        {
            var words = raw.Where(t => t.Kind != TokenKind.Comment).ToList();
            if (words.Count == 0) continue;
            if (going is not null)
            {
                going.AddRange(words);
                words = going;
                going = null;
            }

            if (words[^1] is { Kind: TokenKind.Mark, Text: "|" or "," })
            {
                going = words;
                continue;
            }

            into = Line(words, into);
        }

        if (going is not null)
        {
            fault(going[^1], $"the file ends after '{going[^1].Text}': something should follow it.");
            into = Line(going, into);
        }

        if (open.Count > 0) Brace(suspect ?? open.Peek().Brace, "this '{' is never closed. A '}' is missing.");
        broken = unmatched;
        return root;

        void Brace(Token at, string message)
        {
            if (!unmatched) fault(at, message);
            unmatched = true;
        }

        static bool Heads(string word, Node node) => node.Head.Count > 0 && node.Head[0].Is(word);

        List<Node> Line(List<Token> words, List<Node> here)
        {
            Node? after = null;
            var column = words[0].Column;
            if (words[0].Is("}"))
            {
                if (open.Count == 0)
                {
                    Brace(words[0], "there is no block to close here.");
                    return here;
                }

                var (closed, around, brace, at) = open.Pop();
                if (at != column) suspect ??= brace;
                here = around;
                if (words.Count == 1) return here;
                if (!words[1].Is("else") && !words[1].Is("otherwise"))
                {
                    fault(words[1], "after '}' only 'else' or 'otherwise' may follow on the same line.");
                    return here;
                }

                after = closed;
                words = words[1..];
            }

            // a step inside a step, an option inside an option and an event inside an event are a forgotten '}': said at the line where it shows, with the block it belongs to
            if (after is null && open.Count > 0 && words[^1].Is("{") && !(words.Count > 1 && words[1].Is(":")) &&
                (TopWords.Contains(words[0].Text) || words[0].Is("on") && open.Count > 1 || words[0].Is("option") && !Heads("choose", open.Peek().Node) && open.Any(o => Heads("choose", o.Node))))
            {
                Brace(words[0], $"a '}}' is missing before this line: the block of line {(suspect ?? open.Peek().Brace).Line} is still open.");
                open.Clear();
                here = root;
            }

            var opens = words[^1].Is("{");
            var node = new Node(opens ? words[..^1] : [.. words]);
            if (node.Head.FirstOrDefault(t => t.Is("{") || t.Is("}")) is { } stray)
                fault(stray, stray.Text == "{" ? "'{' ends its line: what is inside goes on the lines below." : "'}' stands at the start of a line of its own.");
            node.Head.RemoveAll(t => t.Is("{") || t.Is("}"));
            if (after is not null) after.Next = node;
            else if (node.Head.Count > 0) here.Add(node);
            else fault(words[0], "a block needs a word before its '{'.");
            if (!opens) return here;
            node.Body = [];
            if (open.Count == MaxDepth) fault(words[^1], $"blocks inside blocks go {MaxDepth} deep at most. Use a piece.");
            open.Push((node, here, words[^1], column));
            return open.Count > MaxDepth ? [] : node.Body; // what is too deep is read for its braces and thrown away
        }
    }

    /// <summary>The name nearest to a word nobody knows, or null when none is near enough to be what was meant</summary>
    public static string? Nearest(string word, IEnumerable<string> names)
    {
        ArgumentNullException.ThrowIfNull(word);
        if (word.Length > 40) return null;
        var most = Math.Max(1, word.Length / 3);
        return names.Select(n => (Name: n, Away: Distance(word, n))).Where(x => x.Away <= most).OrderBy(x => x.Away).ThenBy(x => x.Name, StringComparer.Ordinal).Select(x => x.Name).FirstOrDefault();
    }

    /// <summary>Letters to add, take, change or swap with the next one</summary>
    private static int Distance(string a, string b)
    {
#pragma warning disable CA1814 // a grid
        var d = new int[a.Length + 1, b.Length + 1];
#pragma warning restore CA1814
        for (var i = 0; i <= a.Length; i++) d[i, 0] = i;
        for (var j = 0; j <= b.Length; j++) d[0, j] = j;
        for (var i = 1; i <= a.Length; i++)
        {
            for (var j = 1; j <= b.Length; j++)
            {
                d[i, j] = Math.Min(Math.Min(d[i - 1, j], d[i, j - 1]) + 1, d[i - 1, j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
                if (i > 1 && j > 1 && a[i - 1] == b[j - 2] && a[i - 2] == b[j - 1]) d[i, j] = Math.Min(d[i, j], d[i - 2, j - 2] + 1);
            }
        }

        return d[a.Length, b.Length];
    }
}
