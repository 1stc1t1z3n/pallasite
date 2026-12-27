using System.Globalization;
using System.Text;
using Pallasite.Game.Content;
using Pallasite.Game.Quest.Files;

namespace Pallasite.Game.Quest.Scripts;

/// <summary>
/// <c>--format-quests</c> and <c>--describe-quests</c>: a script in its one form, and a script told in a few lines to somebody who will not read it
/// (docs/design/quests/quest-language.md, 8)
/// </summary>
internal static class ScriptTools
{
    public const string FormatOption = "--format-quests", DescribeOption = "--describe-quests", JoinOption = "--join";

    /// <summary>
    /// The script in the one form: four spaces for each block, one space between words, one empty line between the blocks of the top and between the events of a
    /// step. The words, the lines and the comments stay as they are. Null when the script cannot be read
    /// </summary>
    public static string? Format(string text)
    {
        var good = true;
        var lines = ScriptReader.Lines(text, (_, _, _) => good = false);
        ScriptReader.Tree(lines, (_, _) => good = false, out _);
        if (!good) return null;
        var into = new StringBuilder(text.Length);
        var depth = 0;
        var goesOn = false;
        var step = false; // the block of the top that is open is a step
        List<Token>? last = null; // the last line that was not empty
        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            if (line.Count == 0) continue;
            var words = line.Count(t => t.Kind != TokenKind.Comment);
            var closes = line[0].Is("}");
            if (closes) depth--;
            if (last is not null && !goesOn && !last[^1].Is("{") && !closes &&
                (lines[i - 1].Count == 0 || last[0].Kind != TokenKind.Comment && (Begins(i) || last[0].Is("}") && depth == 0))) into.Append('\n');
            into.Append(' ', 4 * (depth + (goesOn ? 1 : 0)));
            for (var t = 0; t < line.Count; t++)
            {
                if (t > 0 && Apart(line[t - 1], line[t])) into.Append(' ');
                into.Append(line[t].Raw.TrimEnd());
            }

            into.Append('\n');
            if (words > 0)
            {
                if (depth == 0) step = line[0].Is("step");
                var end = line[words - 1];
                if (end.Is("{")) depth++;
                goesOn = end.Is("|") || end.Is(",");
            }

            last = line;
        }

        return into.ToString();

        // the line, or the comment that stands over it, begins a block of the top or an event of a step
        bool Begins(int at)
        {
            while (at < lines.Count && lines[at].Count > 0 && lines[at][0].Kind == TokenKind.Comment) at++;
            return at < lines.Count && lines[at].Count > 0 && lines[at].FindLast(t => t.Kind != TokenKind.Comment)!.Is("{") && (depth == 0 || depth == 1 && step && lines[at][0].Is("on"));
        }
    }

    /// <summary>Where <see cref="Join"/> breaks a line after its <c>|</c></summary>
    private const int MaxLine = 140;

    /// <summary>
    /// The script with the lines that one person says one after the other made one text, which wraps itself. Lines with a name (<c>@key</c>), with a note or an empty
    /// line between them stay apart. Null when the script cannot be read
    /// </summary>
    public static string? Join(string text)
    {
        if (Format(text) is not { } formed) return null;
        var into = new List<string>();
        (string Who, string Pt, string En)? open = null;
        var from = formed.Split('\n');
        var lines = ScriptReader.Lines(formed, (_, _, _) => { });
        for (var i = 0; i < lines.Count; i++)
        {
            var at = i;
            var words = lines[i];
            if (words is [.., { Text: "|", Kind: TokenKind.Mark }] && i + 1 < lines.Count) words = [.. words, .. lines[++i]];
            if (words is [{ Kind: TokenKind.Word } who, .. var speech] && (speech is [{ Text: ":" }, .. var said] || who.Text == "tell" && (said = speech) is not null) &&
                said is [{ Kind: TokenKind.Text } pt, { Text: "|" }, { Kind: TokenKind.Text } en])
            {
                if (open is { } o && o.Who == who.Text && o.Pt.Length + pt.Raw.Length < QuestTexts.TalkMax && o.En.Length + en.Raw.Length < QuestTexts.TalkMax) open = (o.Who, Two(o.Pt, pt.Raw), Two(o.En, en.Raw));
                else
                {
                    Close();
                    open = (who.Text, pt.Raw, en.Raw);
                }

                continue;
            }

            Close();
            if (at == i && from[i].Length > MaxLine && words is [.., { Kind: TokenKind.Text }, { Text: "|" }, { Kind: TokenKind.Text } last]) into.AddRange([from[i][..(last.Column - 1)], last.Raw]);
            else into.AddRange(from[at..(i + 1)]);
        }

        Close();
        return Format(string.Join('\n', into));

        void Close()
        {
            if (open is not { } o) return;
            var one = $"{o.Who}{(o.Who == "tell" ? "" : ":")} {o.Pt} |";
            if (one.Length + o.En.Length + 8 <= MaxLine) into.Add($"{one} {o.En}");
            else into.AddRange([one, o.En]);
            open = null;
        }

        // the raw texts, with their quotes: a strong that ends one line and begins the next is one
        static string Two(string a, string b) => a.EndsWith("*\"", StringComparison.Ordinal) && b.StartsWith("\"*", StringComparison.Ordinal) ? $"{a[..^2]} {b[2..]}" : $"{a[..^1]} {b[1..]}";
    }

    private static bool Apart(Token before, Token now) =>
        !(before.Is("(") || now.Is(":") || now.Is(",") || now.Is(")") || now.Is("%") ||
          now.Is("(") && before.Kind == TokenKind.Word && before.Text is not ("and" or "or" or "not" or "if"));

    /// <summary>Who gives it, to whom, each step with its goals, and what it pays</summary>
    public static string Describe(ScriptDefinition s, bool pt, IMarkNames names)
    {
        var into = new StringBuilder();
        var c = CultureInfo.InvariantCulture;
        string One(string text) => QuestMarks.Parse(text, []) is { } pieces ? QuestMarks.RenderPlain(pieces, names, []) : text;
        string Called(uint vnum, MarkKind kind) => $"{names.NameOf(kind, vnum.ToString(c)) ?? s.Names.First(n => n.Value.Contains(vnum)).Key} ({vnum})";
        string Any(uint[] monsters) => string.Join(pt ? " ou " : " or ", monsters.Select(m => Called(m, MarkKind.Monster)));
        string Goal(ScriptGoal g)
        {
            var shown = s.Texts.TryGetValue(g.TextKey, out var t) ? One(pt ? t.Pt : t.En) : g.TextKey;
            return g.Kind switch
            {
                GoalKind.Kill => $"{(pt ? "matar" : "kill")} {g.Count} {(g.Levels.Length == 0 ? Any(g.Monsters) : string.Join(", ", g.Levels.Select(l => $"{Any(l.Monsters)} {(l.Max == 0 ? pt ? "acima" : "above" : pt ? $"até ao nível {l.Max}" : $"to level {l.Max}")}")))}{(g.Party == 0 ? "" : pt ? $" em grupo de {g.Party}" : $" with a party of {g.Party}")}",
                GoalKind.Talk => $"{(pt ? "falar com" : "talk to")} {Called(g.Npcs[0], MarkKind.Npc)}",
                GoalKind.Bring => $"{(pt ? "levar" : "bring")} {g.Count} {Called(g.Item, MarkKind.Item)} {(pt ? "a" : "to")} {Called(g.Npcs[0], MarkKind.Npc)}",
                GoalKind.Buy => $"{(pt ? "comprar" : "buy")} {g.Count} {Called(g.Item, MarkKind.Item)}",
                GoalKind.Wear => $"{(pt ? "vestir" : "wear")} {string.Join(pt ? " ou " : " or ", g.Worn.Distinct().Select(i => Called(i, MarkKind.Item)))}",
                GoalKind.Duel => (pt ? "acabar um duelo" : "finish a duel") + (g.OtherLevel == 0 ? "" : pt ? $", outro jogador de nível {g.OtherLevel} ou mais" : $", the other player level {g.OtherLevel} or more") + (g.OtherAccount ? pt ? ", de outra conta" : ", of another account" : ""),
                GoalKind.RaiseSkill => pt ? "pôr um ponto numa habilidade" : "put a point in a skill",
                _ => $"{shown}: {g.Count}",
            };
        }

        string Whose(ItemDef i) => i.Classes.Length == 0 ? "" : $" [{string.Join("/", i.Classes)}{(i.Paths.Length == 0 ? "" : $" {string.Join("/", i.Paths)}")}]";

        string Prize(PayAct p)
        {
            var parts = new List<string>();
            if (p.Reward.Experience > 0) parts.Add($"{p.Reward.Experience} {(pt ? "de experiência" : "experience")}");
            if (p.Reward.PercentOfMissing > 0) parts.Add(pt ? $"{p.Reward.PercentOfMissing}% da experiência que falta" : $"{p.Reward.PercentOfMissing}% of the missing experience");
            if (p.Reward.Yang > 0) parts.Add($"{p.Reward.Yang} yang");
            parts.AddRange(p.Reward.Items.Select(i => $"{i.Count} {Called(i.Item, MarkKind.Item)}{Whose(i)}"));
            return parts.Count == 0 ? pt ? "nada" : "nothing" : string.Join(", ", parts);
        }

        into.Append(c, $"{(pt ? s.Title.Pt : s.Title.En)} ({s.Id})\n");
        into.Append(c, $"  {(pt ? "Quem" : "Who")}: {Called(s.Names[s.From][0], MarkKind.Npc)}, {(pt ? "nível" : "level")} {Math.Max(1, s.MinLevel)}{(s.MaxLevel > 0 ? $"-{s.MaxLevel}" : "+")}");
        if (s.Classes.Length > 0) into.Append(c, $", {string.Join("/", s.Classes)}");
        if (s.Kingdoms.Length > 0) into.Append(c, $", {string.Join("/", s.Kingdoms)}");
        if (s.After.Length > 0) into.Append(c, $", {(pt ? "depois de" : "after")} {string.Join(", ", s.After)}");
        if (s.Rest is not null) into.Append(pt ? ", todos os dias" : ", every day");
        if (s.When is not null) into.Append(pt ? ", com uma condição" : ", on a condition");
        into.Append('\n');
        foreach (var step in s.Steps)
        {
            into.Append(c, $"  {step.Name}: {string.Join("; ", step.Goals.Select(Goal))}");
            if (step.BackName is not null) into.Append(c, $". {(pt ? "Depois voltar a" : "Then back to")} {Called(s.Names[step.BackName][0], MarkKind.Npc)}");
            into.Append('\n');
            foreach (var d in step.Drops)
                into.Append(c, $"    {Called(d.Item, MarkKind.Item)}: {d.Percent}% {(pt ? "de" : "from")} {string.Join(pt ? " ou " : " or ", d.Monsters.Select(m => Called(m, MarkKind.Monster)))}\n");
        }

        foreach (var pay in s.Pays) into.Append(c, $"  {(pay.Mark is null ? pt ? "Prémio" : "Prize" : (pt ? "Pago uma vez, " : "Paid once, ") + pay.Mark)}: {Prize(pay)}\n");
        return into.ToString();
    }

    /// <summary>The two commands: the exit code, or null when the command line holds neither</summary>
    public static async Task<int?> RunAsync(string[] args, TextWriter output, IMarkNames names, CancellationToken token)
    {
        var format = Array.IndexOf(args, FormatOption);
        var describe = Array.IndexOf(args, DescribeOption);
        if (format < 0 && describe < 0) return null;
        var at = Math.Max(format, describe) + 1;
        var report = new ContentReport();
        if (at >= args.Length || args[at].StartsWith("--", StringComparison.Ordinal))
        {
            await output.WriteLineAsync($"{args[at - 1]} needs a file or a folder".AsMemory(), token);
            return 1;
        }

        var path = Path.GetFullPath(args[at]);
        var folder = Directory.Exists(path);
        var verify = args.Contains("--verify");
        var pt = Array.IndexOf(args, "--language") is var l and >= 0 && l + 1 < args.Length && args[l + 1] == "pt";
        var unlike = false;
        foreach (var file in folder ? ContentFiles.List(path, ScriptCompiler.Suffix, report) : [path])
        {
            var name = Path.GetFileName(file);
            if (ContentFiles.Read(Path.GetDirectoryName(file)!, file, ScriptCompiler.MaxBytes, report) is not { } bytes) continue;
            if (describe >= 0)
            {
                if (ScriptCompiler.Read(name, bytes, report) is { Script: { } script }) await output.WriteLineAsync(Describe(script, pt, names).AsMemory(), token);
                continue;
            }

            if (ContentFiles.Decode(name, bytes, report) is not { } text) continue;
            if ((args.Contains(JoinOption) ? Join(text) : Format(text)) is not { } formed)
            {
                ScriptCompiler.Read(name, bytes, report); // a script with a fault is not touched: the faults are said
                continue;
            }

            if (formed == text.Replace("\r\n", "\n", StringComparison.Ordinal)) continue;
            unlike = true;
            await output.WriteLineAsync((verify ? $"{name}: not in the form of {FormatOption}" : $"{name}: written").AsMemory(), token);
            if (!verify) await File.WriteAllTextAsync(file, formed, token);
        }

        if (report.Faults.Count > 0) await output.WriteLineAsync(report.ToText().AsMemory(), token);
        return report.HasErrors || verify && unlike ? 1 : 0;
    }
}
