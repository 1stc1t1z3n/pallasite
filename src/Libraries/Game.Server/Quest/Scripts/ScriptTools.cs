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
    public const string FormatOption = "--format-quests", DescribeOption = "--describe-quests", JoinOption = "--join", TextsOption = "--texts";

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
                if (depth == 0) step = line[0].Is("step") || line[0].Is("steps");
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

    /// <summary>What a payment takes from the player, or null</summary>
    private static string? Taken(PayAct pay, bool pt, Func<uint, string> called)
    {
        var parts = pay.Takes.Select(t => $"{t.Count} {string.Join("/", t.Items.Distinct().Select(called))}").ToList();
        if (pay.Cost > 0) parts.Add($"{pay.Cost} yang");
        return parts.Count == 0 ? null : $"{(pt ? "leva-lhe" : "takes")} {string.Join(", ", parts)}";
    }

    private static string Rides(ScriptGoal goal, bool pt) => !goal.Mounted ? "" : pt ? ", a cavalo" : ", in the saddle";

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
                GoalKind.Kill => $"{(pt ? "matar" : "kill")} {g.Count} {(g.Levels.Length == 0 ? Any(g.Monsters) : string.Join(", ", g.Levels.Select(l => $"{Any(l.Monsters)} {(l.Max == 0 ? pt ? "acima" : "above" : pt ? $"até ao nível {l.Max}" : $"to level {l.Max}")}")))}{(g.Party == 0 ? "" : pt ? $" em grupo de {g.Party}" : $" with a party of {g.Party}")}{(!g.Alone ? "" : pt ? " sozinho" : " alone")}{Rides(g, pt)}",
                GoalKind.Talk => $"{(pt ? "falar com" : "talk to")} {Called(g.Npcs[0], MarkKind.Npc)}",
                GoalKind.Arrive => $"{(pt ? "chegar a" : "arrive at")} {string.Join(", ", g.Places)}{(!g.InOrder ? "" : pt ? ", por esta ordem" : ", in this order")}{Rides(g, pt)}",
                GoalKind.Bring => $"{(pt ? "levar" : "bring")} {g.Count} {Called(g.Item, MarkKind.Item)} {(pt ? "a" : "to")} {Called(g.Npcs[0], MarkKind.Npc)}",
                GoalKind.Hand => $"{(pt ? "entregar" : "hand")} {g.Count} {Called(g.Item, MarkKind.Item)} {(pt ? "a" : "to")} {Called(g.Npcs[0], MarkKind.Npc)}",
                GoalKind.Buy => $"{(pt ? "comprar" : "buy")} {g.Count} {Called(g.Item, MarkKind.Item)}",
                GoalKind.Wear => $"{(pt ? "vestir" : "wear")} {string.Join(pt ? " ou " : " or ", g.Worn.Distinct().Select(i => Called(i, MarkKind.Item)))}",
                GoalKind.Duel => (pt ? "acabar um duelo" : "finish a duel") + (g.OtherLevel == 0 ? "" : pt ? $", outro jogador de nível {g.OtherLevel} ou mais" : $", the other player level {g.OtherLevel} or more") + (g.OtherAccount ? pt ? ", de outra conta" : ", of another account" : ""),
                GoalKind.RaiseSkill => pt ? "pôr um ponto numa habilidade" : "put a point in a skill",
                _ => $"{shown}: {g.Count}",
            };
        }

        string Whose(ItemDef i) => i.Classes.Length == 0 ? "" : $" [{string.Join("/", i.Classes)}{(i.Paths.Length == 0 ? "" : $" {string.Join("/", i.Paths)}")}]";

        string From(uint least) => least == 0 ? "" : $"{least} {(pt ? "a" : "to")} ";

        // one of these each time, as the script has them: 5000 or 10000 experience
        string Either(RewardDef[] or) => string.Join(pt ? " ou " : " or ", or.Select(r => r.Items is [var i] ? $"{i.Count} {Called(i.Item, MarkKind.Item)}" : $"{r.Yang + r.Experience}")) +
                                         (or[0].Yang > 0 ? " yang" : or[0].Experience > 0 ? pt ? " de experiência" : " experience" : "");

        string Prize(PayAct p)
        {
            if (p.Pick is { } pick) return $"{pick.Count} {(pt ? "de" : "of")} [{string.Join("; ", pick.Parts.Select(Either))}]{(pick.All == 0 ? "" : pt ? $", ou tudo em {pick.All}%" : $", or all of it {pick.All}%")}";
            var parts = new List<string>();
            if (p.Reward.Experience > 0) parts.Add($"{From(p.Reward.ExperienceFrom)}{p.Reward.Experience} {(pt ? "de experiência" : "experience")}");
            if (p.Reward.PercentOfMissing > 0) parts.Add(pt ? $"{From(p.Reward.ExperienceFrom)}{p.Reward.PercentOfMissing}% da experiência que falta" : $"{From(p.Reward.ExperienceFrom)}{p.Reward.PercentOfMissing}% of the missing experience");
            if (p.Reward.PercentOfLevel > 0) parts.Add(pt ? $"{From(p.Reward.ExperienceFrom)}{p.Reward.PercentOfLevel}% da experiência do nível {p.Reward.OfLevel}" : $"{From(p.Reward.ExperienceFrom)}{p.Reward.PercentOfLevel}% of the experience of level {p.Reward.OfLevel}");
            if (p.Reward.Yang > 0) parts.Add($"{From(p.Reward.YangFrom)}{p.Reward.Yang} yang");
            if (p.Horse > 0) parts.Add(pt ? $"um cavalo de nível {p.Horse}" : $"a horse of level {p.Horse}");
            if (p.NextHorse) parts.Add(pt ? "mais um nível para o cavalo" : "one level more for his horse");
            if (p.GivesBack is { } back) parts.Add(pt ? $"o yang de '{back}', de volta" : $"the yang of '{back}', back");
            parts.AddRange(p.Bonuses.Select(b => $"{b.Name} +{b.Value} {(pt ? "para sempre" : "for good")}"));
            parts.AddRange(p.Boosts.Select(b => $"{b.Bonus.Name} +{b.Bonus.Value} {(pt ? "durante" : "for")} {b.Seconds / 60} min"));
            parts.AddRange(p.Reward.Items.Select(i => $"{i.Count} {Called(i.Item, MarkKind.Item)}{Whose(i)}"));
            return (parts.Count == 0 ? pt ? "nada" : "nothing" : string.Join(", ", parts)) + (Taken(p, pt, n => Called(n, MarkKind.Item)) is { } taken ? $" ({taken})" : "");
        }

        into.Append(c, $"{(pt ? s.Title.Pt : s.Title.En)} ({s.Id})\n");
        foreach (var use in s.Uses.Where(u => !u.Begins)) into.Append(c, $"  {(pt ? "Ao usar" : "On use")}: {Called(use.Item, MarkKind.Item)}\n");
        if (s.Steps.Length == 0) return into.ToString();
        var used = string.Join(pt ? " ou " : " or ", s.Uses.Select(u => Called(u.Item, MarkKind.Item)));
        into.Append(c, $"  {(pt ? "Quem" : "Who")}: {(s.BeginsByUse ? pt ? $"começa ao usar {used}, que se gasta" : $"begins with the use of {used}, which is used up" : s.ByItself ? pt ? "vem por si" : "comes by itself" : Called(s.Names[s.From][0], MarkKind.Npc))}, {(pt ? "nível" : "level")} {Math.Max(1, s.MinLevel)}{(s.MaxLevel > 0 ? $"-{s.MaxLevel}" : "+")}");
        if (s.Classes.Length > 0) into.Append(c, $", {string.Join("/", s.Classes)}");
        if (s.Kingdoms.Length > 0) into.Append(c, $", {string.Join("/", s.Kingdoms)}");
        if (s.After.Length > 0) into.Append(c, $", {(pt ? "depois de" : "after")} {string.Join(", ", s.After)}");
        if (s.During is { } period) into.Append(c, $", {(pt ? "durante" : "during")} '{period}'{(s.Grace is { } more ? pt ? $" e {ScriptQuest.Lasting(more)} depois" : $" and {ScriptQuest.Lasting(more)} after" : "")}");
        if (s.EachTime) into.Append(pt ? ", uma vez em cada" : ", once in each");
        else if (s.Rest is not null) into.Append(pt ? ", todos os dias" : ", every day");
        if (s.Repeats) into.Append(pt ? ", quantas vezes quiser" : ", as often as he likes");
        if (s.When is not null) into.Append(pt ? ", com uma condição" : ", on a condition");
        into.Append('\n');
        foreach (var hunt in s.Hunts) into.Append(c, $"  {(pt ? "Nível" : "Level")} {hunt.Level}: {string.Join(pt ? "; ou " : "; or ", hunt.Kinds.Select(k => Goal(s.Steps[k.Step].Goals[0])))}. {(pt ? "Prémio" : "Prize")}: {Prize(hunt.Pay)}\n");
        foreach (var book in s.Books)
        {
            // what one of the item is worth to the realm: times how many of them fall in a day
            var average = book.Pay.Pick?.Average() is not var (experience, yang, item) ? ""
                : $", {(pt ? "cerca de" : "about")} {experience:0} {(pt ? "de experiência e" : "experience and")} {yang:0} yang{(item == 0 ? "" : pt ? $", um item {10 * item:0.#} vezes em 10" : $", an item {10 * item:0.#} times in 10")}";
            into.Append(c, $"  {book.Name}: {book.Steps.Length} {(pt ? "caçadas" : "hunts")}{average}\n");
            foreach (var step in book.Steps) into.Append(c, $"    {string.Join(pt ? " e " : " and ", s.Steps[step].Goals.Select(Goal))}\n");
            into.Append(c, $"    {(pt ? "Prémio" : "Prize")}: {Prize(book.Pay)}\n");

        }

        if (s.Hunts.Length + s.Books.Length > 0) return into.ToString();
        foreach (var step in s.Steps)
        {
            into.Append(c, $"  {step.Name}: {string.Join("; ", step.Goals.Select(Goal))}");
            if (step.BackName is not null) into.Append(c, $". {(pt ? "Depois voltar a" : "Then back to")} {Called(s.Names[step.BackName][0], MarkKind.Npc)}");
            into.Append('\n');
            foreach (var d in step.Drops)
                into.Append(c, $"    {Called(d.Item, MarkKind.Item)}: {d.Percent}% {(pt ? "de" : "from")} {string.Join(pt ? " ou " : " or ", d.Monsters.Select(m => Called(m, MarkKind.Monster)))}{(d.Tradeable ? pt ? ", pode ser trocado" : ", can be traded" : "")}{(d.During is { } when ? $", {(pt ? "durante" : "during")} '{when}'" : "")}\n");
        }

        foreach (var pay in s.Pays) into.Append(c, $"  {(pay.Mark is null ? pt ? "Prémio" : "Prize" : (pt ? "Pago uma vez, " : "Paid once, ") + pay.Mark)}: {Prize(pay)}\n");
        return into.ToString();
    }

    /// <summary>
    /// Everything the player can read, in one language and in the order of the script, with the game's names filled in. What changes stands between &lt; and &gt;, a
    /// condition is the line of the script itself, and first come the persons with all their numbers
    /// </summary>
    /// <param name="source">The script, for its conditions</param>
    public static string Tell(ScriptDefinition s, bool pt, IMarkNames names, string source)
    {
        var lines = source.Split('\n');
        var into = new StringBuilder();
        var named = new NamesOfTheScript(names, s);
        string Words(string key, object?[] args)
        {
            if (!s.Texts.TryGetValue(key, out var pair)) return $"<{key}>"; // it stands in the texts file of the realm
            var written = pt ? pair.Pt : pair.En;
            return QuestMarks.Parse(written, []) is { } pieces ? QuestMarks.RenderPlain(pieces, named, args) : written;
        }

        string Case(ScriptText[] each, string[] cases) => $"({string.Join(" / ", each.Select((one, i) => $"[{cases[i]}] {Said(one)}"))})";
        string Hunted(ScriptLevel level) => level.Words is { } words ? Said(words) : string.Join(pt ? " ou " : " or ", level.Monsters.Select(m => named.NameOf(MarkKind.Monster, m.ToString(CultureInfo.InvariantCulture))));
        string Said(ScriptText t) => t.ByClass is { } classes ? Case(classes, ScriptCompiler.ClassNames)
            : t.ByKingdom is { } kingdoms ? Case(kingdoms, ScriptCompiler.KingdomCases)
            : Words(t.Key, [.. t.Args.Select(a => a.Text is { } inner ? Said(inner) : a.Levels is { } levels
                ? "(" + string.Join(" / ", levels.Select(l => $"[{(l.Max == 0 ? pt ? "acima" : "above" : pt ? $"até {l.Max}" : $"to {l.Max}")}] {Hunted(l)}")) + ")" : a.Item is { } items ? string.Join("/", items.Distinct().Select(i => named.NameOf(MarkKind.Item, i.ToString(CultureInfo.InvariantCulture)))) : a.Words is { } words ? $"<{words.One}|{words.Many}>" : $"<{a.Name}>")]);
        string Person(uint vnum) => names.NameOf(MarkKind.Npc, vnum.ToString(CultureInfo.InvariantCulture)) is { } called ? $"{vnum} ({called})" : $"{vnum}";
        void Line(int deep, string text) => into.Append(' ', 2 * deep).Append(text).Append('\n');
        string Asked(int line) => line >= 1 && line <= lines.Length ? lines[line - 1].Trim().TrimStart('}').TrimEnd('{').Trim() : "if";

        void Acts(IEnumerable<Act> acts, int deep)
        {
            foreach (var act in acts)
            {
                switch (act)
                {
                    case SayAct say: Line(deep, Said(say.Text)); break;
                    case PageAct: Line(deep, "---"); break;
                    case GoAct { Step: GoAct.Beginning }: Line(deep, pt ? "(volta ao início)" : "(back to the beginning)"); break;
                    case GoAct go: Line(deep, $"({(pt ? "passo" : "step")} {s.Steps[go.Step].Name})"); break;
                    case StopAct: Line(deep, pt ? "(fim da conversa)" : "(the talk ends)"); break;
                    case AgainAct: Line(deep, pt ? "(pergunta outra vez)" : "(asks again)"); break;
                    case IfAct branch:
                        Line(deep, Asked(branch.Line) + ":");
                        Acts(branch.Then, deep + 1);
                        if (branch.Else is [IfAct]) Acts(branch.Else, deep);
                        else if (branch.Else.Length > 0)
                        {
                            Line(deep, "else:");
                            Acts(branch.Else, deep + 1);
                        }

                        break;
                    case ChooseAct choose:
                        foreach (var option in choose.Options)
                        {
                            Line(deep, $"> {Said(option.Text)}{(option.When is null ? "" : pt ? " (com uma condição)" : " (on a condition)")}");
                            Acts(option.Then, deep + 1);
                        }

                        break;
                    case PayAct pay:
                        if (Taken(pay, pt, n => named.NameOf(MarkKind.Item, n.ToString(CultureInfo.InvariantCulture)) ?? "") is { } taken) Line(deep, $"({taken})");
                        if (pay.Notice is { } notice) Line(deep, $"{(pt ? "aviso no mapa" : "notice on the map")}: {Said(notice)}");
                        Otherwise(pay.Otherwise, deep);
                        break;
                    case OpenPathAct open: Otherwise(open.Otherwise, deep); break;
                    case SetPathAct path: Otherwise(path.Otherwise, deep); break;
                    case InputAct input:
                        Line(deep, $"({(pt ? "escreve" : "writes")} \"{input.Word}\")");
                        Otherwise(input.Otherwise, deep);
                        break;
                    case ChooseSkillAct skill:
                        Line(deep, Said(skill.Question));
                        Line(deep, pt ? "> (as habilidades que pode treinar)" : "> (the skills he can train)");
                        Otherwise(skill.Otherwise, deep);
                        break;
                    case TrainSkillAct train:
                        Line(deep, pt ? "(treina a habilidade)" : "(trains the skill)");
                        Otherwise(train.Otherwise, deep);
                        break;
                }
            }
        }

        void Otherwise(Act[]? acts, int deep)
        {
            if (acts is not { Length: > 0 }) return;
            Line(deep, "otherwise:");
            Acts(acts, deep + 1);
        }

        void Event(string title, IEnumerable<Act>? acts)
        {
            if (acts is null) return;
            var before = into.Length;
            Line(1, title + ":");
            var began = into.Length;
            Acts(acts, 2);
            if (into.Length == began) into.Length = before; // an event with no words
        }

        void One(string title, ScriptText? text)
        {
            if (text is not null) Line(1, $"{title}: {Said(text)}");
        }

        foreach (var (name, numbers) in s.Names)
        {
            if (!s.Persons.Contains(name)) continue;
            Line(1, $"{name} = {string.Join(", ", numbers.Select(Person))}");
        }

        if (s.Texts.ContainsKey("counter")) Line(1, $"counter: {Words("counter", [])}");
        One("full", s.Full);
        One("busy", s.Busy);
        One("level", s.TooLow);
        One("during", s.Away);
        One(s.EachTime ? "each time" : "daily", s.Rest);
        Event("offer", s.Offer);
        One("accept", s.Accept);
        One("refuse", s.Refuse);
        One("refused", s.Refused);
        Event("on accept", s.Accepted);
        foreach (var use in s.Uses.Where(u => !u.Begins)) Event($"on use {named.NameOf(MarkKind.Item, use.Item.ToString(CultureInfo.InvariantCulture))}", use.Acts);
        foreach (var step in s.Steps)
        {
            Line(0, "");
            Line(1, $"step {step.Name}");
            foreach (var goal in step.Goals) Line(1, $"goal: {Words(goal.TextKey, [])}");
            foreach (var note in step.Notes) Line(1, $"note: {Said(note.Text)}");
            if (step.BackKey is { } back) Line(1, $"back: {Words(back, [])}");
            if (s.Texts.ContainsKey($"letter.{step.Name}")) Line(1, $"letter: {Words($"letter.{step.Name}", [])}");
            foreach (var (person, acts) in step.Talks) Event($"on talk {person}", acts);
            foreach (var hand in step.Hands) Event($"on hand {named.NameOf(MarkKind.Item, hand.Item.ToString(CultureInfo.InvariantCulture))} to {hand.Person}", hand.Acts);
            if (step.Limit is { } limit) Event($"limit, {ScriptQuest.Lasting(limit.Seconds)}", limit.Then);
            foreach (var (goal, acts) in step.Counted) Event($"on counted {goal}", acts);
            foreach (var (what, acts) in step.Broken) Event($"on {what}", acts);
            Event("on done", step.Done);
            Event("on path chosen", step.PathChosen);
        }

        return into.ToString();
    }

    /// <summary>The game's names and, without the realm's tables, the names of the script</summary>
    private sealed class NamesOfTheScript(IMarkNames game, ScriptDefinition s) : IMarkNames
    {
        public string? NameOf(MarkKind kind, string arg) =>
            game.NameOf(kind, arg) ?? (uint.TryParse(arg, NumberStyles.None, CultureInfo.InvariantCulture, out var vnum) ? s.Names.FirstOrDefault(n => n.Value.Contains(vnum)).Key : null);

        public uint IdOf(MarkKind kind, string arg) => game.IdOf(kind, arg);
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
                if (ScriptCompiler.Read(name, bytes, report) is { Script: { } script })
                    await output.WriteLineAsync((Describe(script, pt, names) + (args.Contains(TextsOption) ? "\n" + Tell(script, pt, names, ContentFiles.Decode(name, bytes, report) ?? "") : "")).AsMemory(), token);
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
