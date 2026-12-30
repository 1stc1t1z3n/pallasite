using System.Globalization;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Players;
using Pallasite.API.Game.Types.Skills;

namespace Pallasite.Game.Quest.Scripts;

/// <summary><c>--play-quest</c>: a quest in the terminal, by commands that are typed or stand in a file, or every way through its talks at once</summary>
internal static class QuestPlayTool
{
    public const string Option = "--play-quest", AllWaysOption = "--all-ways", CommandsOption = "--commands";

    public const string Commands = """
          0, 1, 2...            that answer. Also: next (the next page), type <word> (in a box), close (the window, unanswered)
          talk <person>         hand <item> to <person>    letter (its line in the quest page)
          kill <monster> [n]    arrive <place>    duel [level]    buy <item> [n]    wear <item>    use <item>
          path a|b              skill [grade]     (a point in a skill of his path, or that skill at a grade of a grand master)
          ride, dismount        horse <level>
          goals                 everything the step asks for is done, for what one player alone cannot do
          wait <n> minutes      also seconds, hours, days. relog; or logout, wait..., login
          period <name> on|over the period of the script begins (another one, as next year's) or ends. One that the options do not have is on from the start
          roll <n>              the next draw of the dice: 10 is a yes for 'chance 10%' and more. Without it they are thrown, and shown
          leave                 he walks away from the person, with the window open
          bag <item> [n]        puts it there. Also: bag full [n] (n places stay free), bag empty
          yang <n>  level <n>  map <name>  done <quest>
          state                 the step, what is saved, the panel and the bag
          back                  as if the last command had not been given
          expect <text>         a fault if what the last command showed has no such text (for a file of commands)
          skip <step>...        only in the file for --all-ways: he need not come to these steps
          help, quit
        """;

    /// <returns>The exit code, or null when it is not asked for</returns>
    public static async Task<int?> RunAsync(string[] args, TextReader input, TextWriter output, CancellationToken token)
    {
        var at = Array.IndexOf(args, Option);
        if (at < 0) return null;
        void Say(string line) => output.WriteLine(line);
        if (at + 1 >= args.Length || !File.Exists(args[at + 1]))
        {
            Say($"{Option} needs the file of a quest: {Option} content/quests/sino_01.quest");
            return 1;
        }

        if (OptionsOf(args, Say) is not { } options) return 1;
        var file = Files.QuestCheck.ValueOf(args, CommandsOption);
        if (file is not null && !File.Exists(file))
        {
            Say($"there is no file {file}");
            return 1;
        }

        if (args.Contains(AllWaysOption)) return await QuestWays.PrintAsync(args[at + 1], options, file is null ? [] : [.. (await File.ReadAllLinesAsync(file, token)).Select(Bare).Where(l => l.Length > 0)], Say, token) ? 0 : 1;

        // the same dice for every try, so that 'back' may play the others again
        using var game = new Terminal(args[at + 1], options, Environment.TickCount, Say);
        if (!await game.StartAsync(token)) return 1;
        using var commands = file is null ? null : File.OpenText(file);
        while (true)
        {
            if (commands is null) await output.WriteAsync("> ".AsMemory(), token);
            if (await (commands ?? input).ReadLineAsync(token) is not { } line) break;
            line = Bare(line);
            if (line.Length == 0) continue;
            if (commands is not null) Say($"> {line}");
            if (line == "quit") break;
            if (await game.DoAsync(line, token) is not { } wrong) continue;
            Say($"! {wrong}");
            if (commands is not null) return 1; // a file is a test: the first thing that cannot be done ends it
        }

        return 0;
    }

    /// <summary>A command without what a // says of it</summary>
    private static string Bare(string line) => line.Split("//")[0].Trim();

    private static QuestPlayOptions? OptionsOf(string[] args, Action<string> say)
    {
        var (level, named, realm, language) = (Files.QuestCheck.ValueOf(args, "--level"), Files.QuestCheck.ValueOf(args, "--class"), Files.QuestCheck.ValueOf(args, "--kingdom"), Files.QuestCheck.ValueOf(args, "--language"));
        var (which, kingdom) = (Array.IndexOf(ScriptCompiler.ClassNames, named ?? "warrior"), Array.IndexOf(ScriptCompiler.KingdomNames, realm ?? "shinsoo"));
        if (level is not null && !(byte.TryParse(level, NumberStyles.None, CultureInfo.InvariantCulture, out var given) && given > 0)) say("--level is a number from 1 to 255");
        else if (which < 0) say($"--class is one of {string.Join(", ", ScriptCompiler.ClassNames)}");
        else if (kingdom < 0) say($"--kingdom is one of {string.Join(", ", ScriptCompiler.KingdomNames)}");
        else if (language is not (null or "pt" or "en")) say("--language is pt or en");
        else if (Files.QuestCheck.ValueOf(args, "--data") is { } data && !Directory.Exists(data)) say($"there is no folder {data}");
        else if (Files.QuestCheck.ValueOf(args, "--config") is { } config && !File.Exists(config)) say($"there is no file {config}");
        else
        {
            return new QuestPlayOptions(level is null ? (byte)0 : byte.Parse(level, CultureInfo.InvariantCulture), which == (int)EPlayerClass.LYCAN ? EPlayerClassGendered.LYCAN_MALE : (EPlayerClassGendered)which, (EEmpire)(kingdom + 1), language == "pt" ? Language.Pt : Language.En)
            {
                Data = Files.QuestCheck.ValueOf(args, "--data"), Config = Files.QuestCheck.ValueOf(args, "--config"),
            };
        }

        return null;
    }

    /// <summary>One player at a terminal. <c>back</c> plays everything but the last command again: the clock and the dice are the same</summary>
    internal sealed class Terminal(string file, QuestPlayOptions options, int seed, Action<string> output) : IDisposable
    {
        private readonly List<string> _done = [];
        private readonly List<string> _shown = []; // by the last command
        private QuestPlay? _play;
        private bool _silent;
        private int _pages;
        private (string State, KeyValuePair<string, int>[] Flags) _saved = ("", []);
        private string[] _panel = [];
        private string? _waits; // the line of a quest that comes by itself
        private (Dictionary<uint, int> Bag, uint Yang, uint Experience, byte Level, byte Horse) _has = ([], 0, 0, 0, 0);

        public QuestPlay Play => _play!;

        public async Task<bool> StartAsync(CancellationToken token)
        {
            _play?.Dispose();
            (_pages, _saved, _panel, _waits) = (0, ("", []), [], null);
            _play = await QuestPlay.StartAsync(file, options, seed, Say, token);
            if (_play is null) return false;
            _play.Dice.Told = Say;
            _has = _play.Holds;
            Say($"{_play.Script.Title.Pt} | {_play.Script.Title.En} ({_play.Script.Id}): a player of level {_has.Level}. 'help' lists what he can do");
            Report();
            return true;
        }

        public void Dispose() => _play?.Dispose();

        private void Say(string line)
        {
            _shown.Add(line);
            if (!_silent) output(line);
        }

        /// <returns>null when it was done, else why not</returns>
        public async Task<string?> DoAsync(string line, CancellationToken token)
        {
            var words = line.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (words[0] == "expect") return line.Length > 7 && _shown.Exists(s => s.Contains(line[7..].Trim(), StringComparison.Ordinal)) ? null : $"it was not shown: {line[6..].Trim()}";
            if (words[0] == "help")
            {
                output(Commands);
                return null;
            }

            _shown.Clear();
            if (words[0] == "back")
            {
                if (_done.Count == 0) return "nothing was done yet";
                string[] again = [.. _done.SkipLast(1)];
                _done.Clear();
                _silent = true;
                await StartAsync(token);
                foreach (var before in again) await DoAsync(before, token);
                _silent = false;
                _shown.Clear();
                State();
                return null;
            }

            if (words[0] == "state")
            {
                State();
                return null;
            }

            var wrong = Play.IsAway && words[0] is not ("wait" or "login" or "period") ? "he is not in the game: 'login' first" : Do(Play, words);
            if (wrong is not null) return wrong;
            _done.Add(line);
            Report();
            return Play.Trouble();
        }

        /// <summary>What the last command changed: the pages, the step, what is saved, what he has and the panel</summary>
        private void Report()
        {
            for (; _pages < Play.Pages.Count; _pages++) foreach (var line in Written(Play.Pages[_pages])) Say(line);
            var (saved, has) = (Play.Saved, Play.Holds);
            if (saved.State != _saved.State) Say($"[step] {(saved.State.Length == 0 ? "none" : saved.State)}");
            var before = _saved.Flags.ToDictionary();
            var now = saved.Flags.ToDictionary();
            foreach (var flag in now.Keys.Union(before.Keys).Order(StringComparer.Ordinal))
                if (now.GetValueOrDefault(flag) != before.GetValueOrDefault(flag)) Say($"[saved] {flag} = {Play.Shown(flag, now.GetValueOrDefault(flag))}");
            foreach (var line in Changed(Play.Script, _has, has)) Say(line);
            string[] panel = Play.IsAway ? _panel : [.. Play.Panel()];
            if (!panel.SequenceEqual(_panel)) Say($"[panel] {(panel.Length == 0 ? "empty" : string.Join("; ", panel))}");
            var waits = Play.IsAway ? null : Play.Waiting;
            if (waits is not null && waits != _waits) Say($"[line] {waits}: 'letter' opens it");
            (_saved, _has, _panel, _waits) = (saved, has, panel, waits);
        }

        private void State()
        {
            var saved = Play.Saved;
            Say($"[step] {(saved.State.Length == 0 ? "none" : saved.State)}");
            foreach (var (flag, value) in saved.Flags) Say($"[saved] {flag} = {Play.Shown(flag, value)}");
            Say($"[panel] {(_panel.Length == 0 ? "empty" : string.Join("; ", _panel))}");
            Say($"[bag] {(_has.Bag.Count == 0 ? "empty" : string.Join(", ", _has.Bag.Select(i => $"{NameOf(Play.Script, i.Key)} {i.Value}")))}; {_has.Yang} yang, level {_has.Level}{(_has.Horse > 0 ? $", horse {_has.Horse}" : "")}");
            if (Play.Waits > 0) foreach (var line in Written(Play.Pages[^1])) Say(line);
        }
    }

    internal static string NameOf(ScriptDefinition script, uint item) => script.Names.FirstOrDefault(n => Array.IndexOf(n.Value, item) >= 0).Key ?? item.ToString(CultureInfo.InvariantCulture);

    /// <summary>What he got and what was taken from him, a line for each</summary>
    internal static IEnumerable<string> Changed(ScriptDefinition script, (Dictionary<uint, int> Bag, uint Yang, uint Experience, byte Level, byte Horse) had, (Dictionary<uint, int> Bag, uint Yang, uint Experience, byte Level, byte Horse) has)
    {
        foreach (var item in has.Bag.Keys.Union(had.Bag.Keys))
            if (has.Bag.GetValueOrDefault(item) - had.Bag.GetValueOrDefault(item) is not 0 and var more) yield return $"[bag] {NameOf(script, item)} {more:+0;-0}";
        if (has.Yang != had.Yang) yield return $"[yang] {(long)has.Yang - had.Yang:+0;-0}";
        if (has.Level != had.Level) yield return $"[level] {has.Level}";
        if (has.Experience != had.Experience) yield return $"[experience] {(long)has.Experience - had.Experience:+0;-0}";
        if (has.Horse != had.Horse) yield return $"[horse] level {has.Horse}";
    }

    /// <summary>One command that does something to the player</summary>
    /// <returns>null when it was done, else why not</returns>
    internal static string? Do(QuestPlay play, string[] words)
    {
        var name = words.Length > 1 ? words[1] : "";
        var count = 1;
        if (words[0] is "kill" or "buy" or "bag" && words.Length > 2 && !(int.TryParse(words[2], NumberStyles.None, CultureInfo.InvariantCulture, out count) && count is > 0 and <= 10_000)) return "how many is a number from 1 to 10000";
        var number = int.TryParse(name, NumberStyles.None, CultureInfo.InvariantCulture, out var given) ? given : -1;
        if (words.Length == 1 && int.TryParse(words[0], NumberStyles.None, CultureInfo.InvariantCulture, out var answer)) return play.Answer(answer);
        switch (words[0])
        {
            case "next": return play.Next();
            case "type": return play.Type(string.Join(' ', words[1..]));
            case "talk": return play.Talk(name);
            case "hand": return words is [_, _, "to", var person] ? play.Hand(name, person) : "hand <item> to <person>";
            case "kill": return play.Kill(name, count);
            case "arrive": return play.Arrive(name);
            case "buy": return play.Buy(name, count);
            case "wear": return play.Wear(name);
            case "use": return play.Use(name);
            case "path": return play.ChoosePath(name);
            case "goals": return play.Reach();
            case "ride": return play.Ride(on: true);
            case "dismount": return play.Ride(on: false);
            case "duel" when name.Length == 0 || number is > 0 and < 256: return play.Duel((byte)(name.Length == 0 ? play.Player.Player.Level : number));
            case "skill" when name.Length == 0 || number is > 0 and <= 10: return play.RaiseSkill(Math.Max(0, number));
            case "bag" when name == "full": return play.FillBag(words.Length > 2 ? count : 0);
            case "bag" when name == "empty": play.EmptyBag(); return null;
            case "bag": return play.Put(name, count);
            case "horse" when number is >= 0 and <= 30: play.SetHorse((byte)number); return null;
            case "yang" when number >= 0: play.SetYang((uint)number); return null;
            case "level" when number is > 0 and < 256: play.SetLevel((byte)number); return null;
            case "period" when words.Length == 3: return play.Season(name, words[2]);
            case "map" when name.Length > 0: play.SetMap(name); return null;
            case "done" when name.Length > 0: play.Finished(name); return null;
            case "roll" when number >= 0: play.Dice.Laid.Enqueue(number); return null;
            case "letter": return play.Letter();
            case "leave": play.Leave(); return null;
            case "close": play.Close(); return null;
            case "logout": play.GoAway(); return null;
            case "login": play.ComeBack(); return null;
            case "relog": play.GoAway(); play.ComeBack(); return null;
            case "wait" when number > 0 && words.Length == 3 && TimeOf(words[2]) is { } unit && number <= 366 * TimeSpan.FromDays(1) / unit: play.Wait(number * unit); return null;
            default: return "that is not a command, or not all of it: 'help' lists them";
        }
    }

    private static TimeSpan? TimeOf(string unit) => unit.TrimEnd('s') switch
    {
        "second" => TimeSpan.FromSeconds(1), "minute" => TimeSpan.FromMinutes(1), "hour" => TimeSpan.FromHours(1), "day" => TimeSpan.FromDays(1), _ => null,
    };

    /// <summary>A page for the terminal: its lines, and what may be answered</summary>
    internal static IEnumerable<string> Written(string page)
    {
        foreach (var line in QuestPlay.LinesOf(page)) yield return $"  {line}";
        var options = QuestPlay.OptionsOf(page);
        for (var i = 0; i < options.Length; i++) yield return $"    {i}  {options[i]}";
        if (page.EndsWith("[NEXT]", StringComparison.Ordinal)) yield return "    next";
        if (page.EndsWith("[INPUT]", StringComparison.Ordinal)) yield return "    type <word>";
    }
}

/// <summary>
/// <c>--play-quest ... --all-ways</c>: every answer to every question and both ends of every draw, from every state a player can be saved in, printed once each. In a state
/// he talks to each person with a full pocket and with an empty one, uses each item, has the goals done, comes back two days later, and sees its periods end and begin again; what gives him an item is tried
/// with a full bag too. The steps that he never came to are named at the end
/// </summary>
internal static partial class QuestWays
{
    private const int MaxPlays = 5_000, MaxStates = 500, TwoDays = 2 * 86400;

    /// <param name="Path">With <paramref name="Horse"/>: what a quest changes of a player that it may ask about later</param>
    /// <param name="Season">0: the periods are as they were at the start; 1: they ended; 2: the next ones began. That was at <paramref name="SeasonAt"/></param>
    private sealed record Node(string Name, QuestStateData[] Saved, TimeSpan Later, ESkillGroup Path = 0, byte Horse = 0, int Season = 0, TimeSpan SeasonAt = default);

    /// <param name="Full">His bag is full, with none of these in it: they are what the same way gave him, and would join their like</param>
    private sealed record Way(Node From, string What, bool Rich, int[] Decisions, uint[]? Full = null);

    /// <summary>A talk as it is told. The same one with other numbers (3 to go, 2 to go) is told once, with all of them</summary>
    private sealed class Told(string? title, string[] lines)
    {
        private readonly List<SortedSet<string>> _numbers = [];

        public string? Title => title;

        public void Add(IEnumerable<string> same)
        {
            var i = 0;
            foreach (var number in same.SelectMany(l => Number().Matches(l)).Select(m => m.Value))
            {
                if (_numbers.Count == i) _numbers.Add(new(Comparer<string>.Create((a, b) => a.Length != b.Length ? a.Length - b.Length : string.CompareOrdinal(a, b)))); // the shorter is the smaller
                _numbers[i++].Add(number);
            }
        }

        public IEnumerable<string> Lines()
        {
            var i = 0;
            foreach (var line in lines) yield return Number().Replace(line, _ => _numbers[i++] is { Count: > 3 } many ? $"{many.Min}..{many.Max}" : string.Join(" or ", _numbers[i - 1]));
        }
    }

    [System.Text.RegularExpressions.GeneratedRegex(@"\d+(?:[.,]\d{3})*")]
    private static partial System.Text.RegularExpressions.Regex Number();

    /// <param name="before">Commands that make the player what he is before anything is tried: his path, his horse. <c>skip</c> names the steps that he need not come to</param>
    /// <returns>Whether the script could be read, the commands done, and every step but those come to</returns>
    public static async Task<bool> PrintAsync(string file, QuestPlayOptions options, string[] before, Action<string> say, CancellationToken token)
    {
        var heard = new List<string>(); // the lines of the chat, and what the server would log
        using var server = await QuestPlay.StartAsync(file, options, 0, heard.Add, token);
        if (server is null)
        {
            heard.ForEach(say);
            return false;
        }

        var skipped = before.Where(l => Words(l)[0] == "skip").SelectMany(l => Words(l)[1..]).ToHashSet();
        before = [.. before.Where(l => Words(l)[0] != "skip")];
        if (skipped.FirstOrDefault(s => server.Script.StepNamed(s) is null) is { } none)
        {
            say($"! skip: there is no step '{none}'");
            return false;
        }

        using (var first = server.Again())
        {
            foreach (var line in before)
            {
                if (QuestPlayTool.Do(first, Words(line)) is not { } wrong) continue;
                say($"! {line}: {wrong}");
                return false;
            }
        }

        var (states, asked, printed) = (new HashSet<string>(), new HashSet<string>(), new HashSet<string>());
        var ways = new Stack<Way>();
        var nodes = new Queue<Node>([new Node("", [], default)]);
        var plays = 0;
        string? title = null, noRoom = null;
        var (told, alike, reached) = (new List<Told>(), new Dictionary<string, Told>(), new HashSet<string>());
        var named = new HashSet<string>();
        while (nodes.TryDequeue(out var node))
        {
            token.ThrowIfCancellationRequested();
            using (var look = At(node, true))
            {
                if (!states.Add(look.Standing())) continue;
                if (states.Count > MaxStates) break;
                title = $"== {(node.Name.Length == 0 ? "before the start" : $"step {node.Name}")}{(look.Panel().ToArray() is { Length: > 0 } panel ? $" == {string.Join("; ", panel)}" : "")}";
                if (named.Add(node.Name)) Tell([]); // each step is named; the same step in another state only when he reads something new there
                string[] what = [.. look.Waiting is null && look.Step is not { Hunted.Length: > 0 } ? Array.Empty<string>() : ["letter"], .. look.Script.Persons.Select(p => $"talk {p}"), .. look.Script.Uses.Select(u => $"use {u.Name}"), .. look.Step?.Hands.Select(h => $"hand {QuestPlayTool.NameOf(look.Script, h.Item)} to {h.Person}") ?? [], .. look.Step is { Broken.Count: > 0 } ? new[] { "gets off", "is put elsewhere", "leaves the game and comes back" } : [], "goals", "two days later",
                    .. look.AnyPeriodIsOn && node.Season == 0 ? new[] { "period over" } : !look.AnyPeriodIsOn && look.Script.Periods.Length > 0 && node.Season < 2 ? ["period on"] : [],
                    .. look.Script.Grace is not null && look.Step is not null && !look.AnyPeriodIsOn ? new[] { "days after the period over" } : []];
                foreach (var each in what.Reverse())
                {
                    if (Words(each)[0] is "talk" or "use" or "hand" or "letter") ways.Push(new Way(node, each, false, []));
                    ways.Push(new Way(node, each, true, []));
                }
            }

            while (ways.TryPop(out var way) && plays++ < MaxPlays) Play(way);
            if (plays >= MaxPlays) break;
        }

        if (states.Count > MaxStates || plays >= MaxPlays) say($"== it stops here: there are more than {MaxStates} states or {MaxPlays} ways");
        foreach (var each in told)
        {
            if (each.Title is { } step) say(step);
            foreach (var line in each.Lines()) say(line);
        }

        if (noRoom is not null) say($"! {noRoom}");
        string[] never = [.. server.Script.Steps.Select(s => s.Name).Where(s => !reached.Contains(s) && !skipped.Contains(s))];
        if (never.Length > 0) say($"! he never came to: {string.Join(", ", never)}. Say in the file of --commands what he needs to come there (his horse, his path, 'ride'), or 'skip' and the steps that are for another player");
        return never.Length == 0 && noRoom is null;

        static string[] Words(string line) => line.Split(' ', StringSplitOptions.RemoveEmptyEntries);

        static string? Seasons(QuestPlay play, string what)
        {
            foreach (var period in play.Script.PeriodNames.Keys) play.Season(period, what); // 'already' is fine: two names may be one period
            return null;
        }

        Told Tell(string[] lines)
        {
            told.Add(new Told(title, lines));
            title = null;
            return told[^1];
        }

        QuestPlay At(Node node, bool rich)
        {
            var play = server.Again();
            foreach (var line in before) QuestPlayTool.Do(play, Words(line));
            play.Wait(node.SeasonAt);
            if (node.Season > 0) Seasons(play, "over");
            if (node.Season > 1) Seasons(play, "on");
            play.Wait(node.Later - node.SeasonAt);
            if (node.Path != 0 && node.Path != play.Player.Player.SkillGroup) play.ChoosePath(node.Path == ESkillGroup.BRANCH_A ? "a" : "b");
            if (node.Horse != 0 && node.Horse != play.Player.Player.HorseLevel) play.SetHorse(node.Horse);
            if (node.Saved.Length > 0) play.ComeIn(node.Saved, playing: true);
            foreach (var quest in play.Script.After) play.Finished(quest);
            if (play.Script.ByItself) play.GrowUp();
            heard.Clear();
            if (!rich) return play;
            play.SetYang(1_000_000_000);
            foreach (var item in play.Script.Taken.Concat(play.Script.Uses.Select(u => u.Item)).Distinct()) play.Put(item.ToString(CultureInfo.InvariantCulture), 50);
            return play;
        }

        void Play(Way way)
        {
            using var play = At(way.From, way.Rich);
            if (way.Full is not null)
            {
                play.EmptyBag(way.Full);
                if ((noRoom ??= play.FillBag()) is not null) return;
            }

            heard.Clear();
            var had = play.Holds;
            play.State.Changed += state => reached.Add(state.Name); // also the ones he only passes through
            var (made, lines, path, page) = (new List<int>(), new List<string>(), new List<string>(), play.Pages.Count);
            play.Dice.Decides = (low, high) =>
            {
                // which hunt an item gives is a step of its own, so each is tried; of any other draw both ends are
                var value = play.Script.Books.Length > 0 && high <= ScriptCompiler.MaxSteps ? low + Decide(high - low + 1) : Decide(2) == 0 ? low : high;
                Note($"the dice {value} of {low} to {high}");
                return value;
            };
            var words = way.What.Split(' ');
            var wrong = words[0] switch
            {
                "talk" => play.Talk(words[1]), "letter" => play.Letter(), "use" => play.Use(words[1]), "hand" => play.Hand(words[1], words[3]), "goals" => play.Reach(), "gets" => play.Ride(on: false), "is" => Elsewhere(), "leaves" => Relog(), "period" => Seasons(play, words[1]), "days" => Later(play.Script.Grace!.Value + 1), _ => Later(TwoDays),
            };
            if (wrong is not null) return;
            var cut = false;
            while (true)
            {
                for (; page < play.Pages.Count; page++) lines.AddRange(QuestPlayTool.Written(play.Pages[page]).Where(l => l != "    next"));
                lines.AddRange(heard);
                heard.Clear();
                if (play.Waits == 0) break;
                if (play.Waits == 1) play.Next();
                else if (play.Waits == 3)
                {
                    var typed = play.WordAsked is { } word && Decide(2) == 0 ? word : "?";
                    Note($"type {typed}");
                    play.Type(typed);
                }
                else
                {
                    // each answer of a question is followed once from the same state: a question that comes again does not go round for ever
                    var answer = Decide(play.Options.Length, $"{play.Standing()}|{way.Rich}|{play.Pages[^1]}");
                    if (answer < 0)
                    {
                        cut = true;
                        break;
                    }

                    Note($"{answer} {play.Options[answer]}");
                    play.Answer(answer);
                }
            }

            if (play.Trouble() is { } trouble) lines.Add($"! {trouble}");
            if (play.State.Name != way.From.Name) lines.Add($"[step] {(play.State.Name.Length == 0 ? "none" : play.State.Name)}");
            reached.Add(play.State.Name);
            var has = play.Holds;
            lines.AddRange(QuestPlayTool.Changed(play.Script, had, has));
            if (lines.Count > 0 && printed.Add($"{way.From.Name}|{string.Join('|', path)}|{string.Join('\n', lines)}"))
            {
                lines.Insert(0, $"-- {way.What}{string.Concat(path.Select(p => $" > {p}"))}{(way.Full is not null ? " (with a full bag)" : way.Rich ? "" : " (with nothing in his bag)")}");
                var same = $"{way.From.Name}|{string.Join(',', made)}|{Number().Replace(string.Join('\n', lines), "#")}";
                if (!alike.TryGetValue(same, out var talk)) alike[same] = talk = Tell([.. lines]);
                talk.Add(lines);
            }

            uint[] got = [.. has.Bag.Where(i => i.Value > had.Bag.GetValueOrDefault(i.Key)).Select(i => i.Key)];
            if (way.Full is null && got.Length > 0) ways.Push(way with { Decisions = [.. made], Full = got });
            if (!cut && !states.Contains(play.Standing()))
            {
                nodes.Enqueue(way.From with
                {
                    Name = play.State.Name, Saved = [play.State.ToData()], Path = play.Player.Player.SkillGroup, Horse = play.Player.Player.HorseLevel,
                    Later = way.From.Later + TimeSpan.FromSeconds(words[0] switch { "two" => TwoDays, "days" => play.Script.Grace!.Value + 1, _ => 0 }),
                    Season = words[0] != "period" ? way.From.Season : words[1] == "over" ? 1 : 2, SeasonAt = words[0] == "period" ? way.From.Later : way.From.SeasonAt,
                });
            }

            string? Elsewhere()
            {
                play.Place();
                return null;
            }

            string? Relog()
            {
                play.GoAway();
                play.ComeBack();
                return null;
            }

            string? Later(int seconds)
            {
                play.Wait(TimeSpan.FromSeconds(seconds));
                return null;
            }

            // what was read up to a decision stands under the way that came first
            void Note(string decision)
            {
                path.Add(decision);
                if (made.Count <= way.Decisions.Length) lines.Clear();
            }

            int Decide(int count, string? question = null)
            {
                if (made.Count < way.Decisions.Length)
                {
                    made.Add(way.Decisions[made.Count]);
                    return made[^1];
                }

                int[] open = [.. Enumerable.Range(0, count).Where(i => question is null || asked.Add($"{question}|{i}"))];
                if (open.Length == 0) return -1;
                foreach (var other in open.Skip(1).Reverse()) ways.Push(way with { Decisions = [.. made, other] });
                made.Add(open[0]);
                return open[0];
            }
        }
    }
}
