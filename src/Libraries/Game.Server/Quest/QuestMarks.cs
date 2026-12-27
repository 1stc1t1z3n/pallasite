using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Pallasite.Game.Quest;

/// <summary>The kinds of mark of a quest text (docs/design/quests/quests-from-files.md, 5c): the numbers are the ones of the window's packet</summary>
internal enum MarkKind : byte
{
    Item = 1,
    Monster = 2,
    Npc = 3,
    Place = 4,
    Count = 5,
    Key = 7,
}

internal enum PieceKind : byte { Text, Arg, Mark, Strong, Paragraph }

/// <summary>
/// One piece of a text read once: plain <see cref="Text"/>, a template argument (<c>{0}</c>, with its optional format in <see cref="Words"/>), a
/// <see cref="Mark"/> with its <see cref="Arg"/> (a vnum or a name) and the optional words of one's own, a strong on/off, or a paragraph
/// </summary>
internal readonly record struct MarkPiece(PieceKind Kind, string Text = "", MarkKind Mark = 0, string Arg = "", string? Words = null);

/// <summary>A line of a text that was wrapped. <paramref name="Goes"/>: it goes on with the sentence of the line before, so a window that wraps by itself joins them</summary>
internal sealed record WrappedLine(List<MarkPiece> Pieces, bool Goes);

/// <summary>What a mark shows: the names are the game's own (an item's, a monster's), found when the text is shown, never when it is read</summary>
internal interface IMarkNames
{
    /// <summary>The name to show for the mark in the player's language, or null when it cannot be found (the words of one's own, or the id, show instead)</summary>
    string? NameOf(MarkKind kind, string arg);

    /// <summary>The id the window gets with the mark: the vnum for an item and a monster, the order of the step for a count, the number of the key; 0 for the others</summary>
    uint IdOf(MarkKind kind, string arg);
}

/// <summary>
/// The marks of a quest text: a closed table, read once into pieces. A text says what is important by meaning, never by colour, and nothing that a player or the
/// data sends is ever read as a mark: only the template of a file is parsed, and a name that holds a mark is shown as it is. One piece list gives the plain text for
/// the original client and the tokens for our window, so the two cannot disagree.
/// </summary>
internal static partial class QuestMarks
{
    /// <summary>The window's body, in bytes of UTF-8 with the tokens (the packet holds it with a 2 byte length)</summary>
    public const int MaxBody = 1200;

    public const byte TokenMark = 0x01, TokenEnd = 0x02, TokenStrong = 0x03, TokenParagraph = 0x04;

    public const int MaxWords = 32;

    /// <summary>The marks one text may hold (an argument and a strong are not marks): a page reads, and the client draws, a few</summary>
    public const int MaxMarks = 12;

    [GeneratedRegex(@"^[a-z0-9_.]{1,32}$", RegexOptions.CultureInvariant)]
    private static partial Regex Name();

    [GeneratedRegex(@"^(\d{1,3})(:([A-Za-z][0-9]{0,2}|[#0.,]{1,8}))?$", RegexOptions.CultureInvariant)]
    private static partial Regex Argument();

    /// <summary>The keys of the client's settings a text may name (<c>{key:skills}</c>): the number is the one the window gets</summary>
    public static readonly IReadOnlyDictionary<string, uint> Keys = new Dictionary<string, uint>(StringComparer.Ordinal)
    {
        ["skills"] = 1,
        ["inventory"] = 2,
        ["character"] = 3,
        ["quests"] = 4,
        ["map"] = 5,
        ["party"] = 6,
        ["guild"] = 7,
    };

    private static MarkKind? KindOf(string word) => word switch
    {
        "item" => MarkKind.Item,
        "monster" => MarkKind.Monster,
        "npc" => MarkKind.Npc,
        "place" => MarkKind.Place,
        "count" => MarkKind.Count,
        "key" => MarkKind.Key,
        _ => null,
    };

    /// <summary>Whether a template holds anything the table reads: a text without it is left to the plain way</summary>
    public static bool HasMarks(string? template) => template is not null && (template.Contains('*', StringComparison.Ordinal) || LooksLikeMark().IsMatch(template) ||
        template.Contains("{{", StringComparison.Ordinal) || template.Contains("}}", StringComparison.Ordinal));

    [GeneratedRegex(@"\{(p|\||\*|[a-z]+:[^}]*)\}", RegexOptions.CultureInvariant)]
    private static partial Regex LooksLikeMark();

    /// <summary>
    /// Reads a template into pieces. Each fault is a line of <paramref name="errors"/> and the result is then null: the closed table, the escapes
    /// (<c>{{</c> <c>}}</c> <c>{|}</c> <c>{*}</c>), arguments (<c>{0}</c>), a strong that opens and closes
    /// </summary>
    public static List<MarkPiece>? Parse(string template, List<string> errors)
    {
        ArgumentNullException.ThrowIfNull(template);
        ArgumentNullException.ThrowIfNull(errors);
        var before = errors.Count;
        var pieces = new List<MarkPiece>();
        var text = new StringBuilder();
        var strong = false;

        void Flush()
        {
            if (text.Length == 0) return;
            pieces.Add(new MarkPiece(PieceKind.Text, text.ToString()));
            text.Clear();
        }

        for (var i = 0; i < template.Length; i++)
        {
            var c = template[i];
            if (c == '}')
            {
                if (i + 1 < template.Length && template[i + 1] == '}') { text.Append('}'); i++; }
                else errors.Add($"a '}}' at {i} closes nothing (write }}}} for the sign)");
                continue;
            }

            if (c == '*')
            {
                Flush();
                pieces.Add(new MarkPiece(PieceKind.Strong));
                strong = !strong;
                continue;
            }

            if (c != '{')
            {
                text.Append(c);
                continue;
            }

            if (i + 1 < template.Length && template[i + 1] == '{') { text.Append('{'); i++; continue; }
            var close = template.IndexOf('}', i + 1);
            if (close < 0)
            {
                errors.Add($"a '{{' at {i} is never closed (write {{{{ for the sign)");
                break;
            }

            var body = template[(i + 1)..close];
            i = close;
            switch (body)
            {
                case "|": text.Append('|'); continue;
                case "*": text.Append('*'); continue;
                case "p": Flush(); pieces.Add(new MarkPiece(PieceKind.Paragraph)); continue;
            }

            if (Argument().Match(body) is { Success: true } arg)
            {
                Flush();
                pieces.Add(new MarkPiece(PieceKind.Arg, Arg: arg.Groups[1].Value, Words: arg.Groups[2].Success ? arg.Groups[2].Value[1..] : null));
                continue;
            }

            var colon = body.IndexOf(':', StringComparison.Ordinal);
            if (colon <= 0 || KindOf(body[..colon]) is not { } kind)
            {
                errors.Add($"'{{{body}}}' is not a mark (item, monster, npc, place, count, key, p)");
                continue;
            }

            var rest = body[(colon + 1)..];
            string? words = null;
            var bar = rest.IndexOf('|', StringComparison.Ordinal);
            if (bar >= 0)
            {
                words = rest[(bar + 1)..];
                rest = rest[..bar];
                if (words.Length is 0 or > MaxWords || words.Any(char.IsControl)) errors.Add($"the words of '{{{body}}}' are 1 to {MaxWords} characters, no control character");
            }

            if (kind is MarkKind.Item or MarkKind.Monster)
            {
                if (!uint.TryParse(rest, NumberStyles.None, CultureInfo.InvariantCulture, out var vnum) || vnum == 0) errors.Add($"'{{{body}}}': {body[..colon]} is a vnum, a number");
            }
            else if (!Name().IsMatch(rest))
            {
                errors.Add($"'{{{body}}}': {body[..colon]} is a name of lower case letters, digits, _ or .");
            }
            else if (kind == MarkKind.Key && !Keys.ContainsKey(rest))
            {
                errors.Add($"'{{{body}}}': the key {rest} is not one of {string.Join(", ", Keys.Keys)}");
            }

            if (kind == MarkKind.Count && words is not null) errors.Add($"'{{{body}}}': a count has no words of its own, it is the number the step asks for");
            Flush();
            pieces.Add(new MarkPiece(PieceKind.Mark, Mark: kind, Arg: rest, Words: words));
        }

        if (strong) errors.Add("a '*' is never closed (write {*} for the sign)");
        var marks = pieces.Count(p => p.Kind == PieceKind.Mark);
        if (marks > MaxMarks) errors.Add($"the text has {marks} marks, at most {MaxMarks}");
        Flush();
        return errors.Count > before ? null : pieces;
    }

    /// <summary>
    /// How long the text is when shown, at the most, for the limits of letters: each mark counts as the longest name of its kind (or its own words), an argument
    /// as three characters, as the check of every text does
    /// </summary>
    public static int ShownLength(IEnumerable<MarkPiece> pieces, IReadOnlyDictionary<MarkKind, int> longest)
    {
        ArgumentNullException.ThrowIfNull(pieces);
        ArgumentNullException.ThrowIfNull(longest);
        var length = 0;
        foreach (var p in pieces)
        {
            length += p.Kind switch
            {
                PieceKind.Text => p.Text.Length,
                PieceKind.Arg => 3,
                PieceKind.Mark => p.Mark == MarkKind.Count ? 3 : p.Words?.Length ?? longest.GetValueOrDefault(p.Mark, 24),
                PieceKind.Paragraph => 1,
                _ => 0,
            };
        }

        return length;
    }

    private static string Format(MarkPiece arg, object?[] args)
    {
        var index = int.Parse(arg.Arg, CultureInfo.InvariantCulture);
        if (index >= args.Length) return "{" + arg.Arg + "}";
        var spec = arg.Words is null ? "{0}" : "{0:" + arg.Words + "}";
        try
        {
            return string.Format(CultureInfo.InvariantCulture, spec, args[index]);
        }
        catch (FormatException)
        {
            return Convert.ToString(args[index], CultureInfo.InvariantCulture) ?? "";
        }
    }

    /// <summary>The name a mark shows when nothing better is found: the words of one's own, else the game's name, else the id as a plain text</summary>
    private static string Shown(MarkPiece p, IMarkNames names) => p.Words ?? names.NameOf(p.Mark, p.Arg) ?? p.Arg;

    /// <summary>
    /// The text in lines of at most <paramref name="max"/> letters as shown, broken between words, never inside a name. A paragraph begins a line, and a strong that
    /// is open at the end of a line is closed there and opened again on the next, so each line stands alone. The arguments are filled in already
    /// </summary>
    public static List<WrappedLine> Wrap(IEnumerable<MarkPiece> pieces, IMarkNames names, int max)
    {
        ArgumentNullException.ThrowIfNull(pieces);
        ArgumentNullException.ThrowIfNull(names);
        var lines = new List<WrappedLine>();
        List<MarkPiece> line = [], word = []; // a word: what stands between two spaces, a name with the comma after it too
        int length = 0, wordLength = 0;
        bool strong = false, strongAtWord = false, goes = false; // the strong as it is, and as it was where the word began

        void EndLine(bool goesOn)
        {
            if (length > 0)
            {
                if (strongAtWord) line.Add(new MarkPiece(PieceKind.Strong));
                lines.Add(new WrappedLine(line, goes));
                line = strongAtWord ? [new MarkPiece(PieceKind.Strong)] : [];
                length = 0;
            }

            goes = goesOn;
        }

        void EndWord()
        {
            if (wordLength > 0)
            {
                if (length > 0 && length + 1 + wordLength > max) EndLine(true);
                if (length > 0) line.Add(new MarkPiece(PieceKind.Text, " "));
                length += (length > 0 ? 1 : 0) + wordLength;
            }

            line.AddRange(word); // with no letters: a strong that stands between spaces
            word.Clear();
            wordLength = 0;
            strongAtWord = strong;
        }

        foreach (var p in pieces)
        {
            switch (p.Kind)
            {
                case PieceKind.Text:
                    var first = true;
                    foreach (var part in p.Text.Split(' '))
                    {
                        if (!first) EndWord();
                        first = false;
                        for (var rest = part; rest.Length > 0;)
                        {
                            var fits = Math.Min(rest.Length, max - Math.Min(wordLength, max));
                            if (fits == 0) { EndWord(); continue; } // longer than a line: cut
                            word.Add(new MarkPiece(PieceKind.Text, rest[..fits]));
                            wordLength += fits;
                            rest = rest[fits..];
                        }
                    }

                    break;
                case PieceKind.Paragraph:
                    EndWord();
                    EndLine(false);
                    break;
                case PieceKind.Strong:
                    word.Add(p);
                    strong = !strong;
                    break;
                default:
                    word.Add(p);
                    wordLength += Shown(p, names).Length;
                    break;
            }
        }

        EndWord();
        EndLine(false);
        return lines;
    }

    /// <summary>The text for the original client: names in place of the marks, a strong as plain text, a paragraph as a space</summary>
    public static string RenderPlain(IEnumerable<MarkPiece> pieces, IMarkNames names, object?[] args)
    {
        ArgumentNullException.ThrowIfNull(pieces);
        ArgumentNullException.ThrowIfNull(names);
        ArgumentNullException.ThrowIfNull(args);
        var text = new StringBuilder();
        foreach (var p in pieces)
        {
            switch (p.Kind)
            {
                case PieceKind.Text: text.Append(p.Text); break;
                case PieceKind.Arg: text.Append(Format(p, args)); break;
                case PieceKind.Mark: text.Append(Shown(p, names)); break;
                case PieceKind.Paragraph: text.Append(' '); break;
            }
        }

        return text.ToString();
    }

    /// <summary>
    /// The body of the window: UTF-8 with the tokens of the packet. A mark goes as its kind and id (an item and a monster with their own words only: the
    /// client draws the name), a text never holds a byte below 0x20, and the body is cut at a piece or at a character, never inside a mark, with a strong
    /// that is open closed again
    /// </summary>
    public static byte[] RenderBody(IEnumerable<MarkPiece> pieces, IMarkNames names, object?[] args, int max = MaxBody)
    {
        ArgumentNullException.ThrowIfNull(pieces);
        ArgumentNullException.ThrowIfNull(names);
        ArgumentNullException.ThrowIfNull(args);
        var body = new List<byte>();
        var strong = false;
        var full = false;
        foreach (var p in pieces)
        {
            if (full) break;
            var room = max - body.Count - (strong ? 1 : 0);
            switch (p.Kind)
            {
                case PieceKind.Text or PieceKind.Arg:
                    var text = Clean(p.Kind == PieceKind.Text ? p.Text : Format(p, args));
                    foreach (var rune in text.EnumerateRunes())
                    {
                        var bytes = Encoding.UTF8.GetBytes(rune.ToString());
                        if (bytes.Length > max - body.Count - (strong ? 1 : 0)) { full = true; break; }
                        body.AddRange(bytes);
                    }

                    break;
                case PieceKind.Mark:
                    var words = p.Mark is MarkKind.Item or MarkKind.Monster ? p.Words ?? "" : Clean(p.Words ?? names.NameOf(p.Mark, p.Arg) ?? p.Arg);
                    var wordBytes = Cut(Encoding.UTF8.GetBytes(words), 255);
                    if (1 + 1 + 4 + 1 + wordBytes.Length + 1 > room) { full = true; break; }
                    body.Add(TokenMark);
                    body.Add((byte)p.Mark);
                    body.AddRange(BitConverter.GetBytes(names.IdOf(p.Mark, p.Arg)));
                    body.Add((byte)wordBytes.Length);
                    body.AddRange(wordBytes);
                    body.Add(TokenEnd);
                    break;
                case PieceKind.Strong:
                    // opening needs room for its end too (the byte kept back counts only for closing it)
                    if (strong ? max - body.Count < 1 : room < 2) { full = true; break; }
                    body.Add(TokenStrong);
                    strong = !strong;
                    break;
                case PieceKind.Paragraph:
                    if (room < 1) { full = true; break; }
                    body.Add(TokenParagraph);
                    break;
            }
        }

        if (strong) body.Add(TokenStrong);
        return [.. body];
    }

    private static string Clean(string text) => text.Any(c => c < ' ') ? string.Concat(text.Select(c => c < ' ' ? ' ' : c)) : text;

    /// <summary>The bytes cut to <paramref name="max"/> on the boundary of a character (never inside a UTF-8 sequence)</summary>
    public static byte[] Cut(byte[] utf8, int max)
    {
        ArgumentNullException.ThrowIfNull(utf8);
        if (utf8.Length <= max) return utf8;
        var end = max;
        while (end > 0 && (utf8[end] & 0xC0) == 0x80) end--; // a continuation byte starts nothing: back to the start of the character
        return utf8[..end];
    }
}
