using Pallasite.Game.Content;
using Pallasite.Game.Quest.Files;

namespace Pallasite.Game.Quest.Scripts;

internal sealed partial class ScriptCompiler
{
    /// <summary>Where a statement stands: who the player talks to (null: nobody), and what is allowed there</summary>
    private sealed record Context(ScriptStep? Step)
    {
        /// <summary>The person of the talk; null outside a talk, where a line is a line of the chat</summary>
        public string? Person { get; init; }

        public bool Offer { get; init; }

        /// <summary>An <c>on counted</c>: it happens at every kill, so it only says things</summary>
        public bool Counted { get; init; }

        /// <summary>He got off, was put somewhere or leaves: nothing in it may wait</summary>
        public bool Broken { get; init; }

        /// <summary>An <c>on use</c>: nobody is there and nothing is saved</summary>
        public bool Use { get; init; }

        /// <summary>A <c>choose skill</c> stands before this line</summary>
        public bool Skill { get; init; }
        public bool Accept { get; init; }

        /// <summary>The prize of a hunt that an item gave: it may be drawn (<c>pick</c>), because its number was saved when he used the item</summary>
        public bool Picks { get; init; }
        public bool InOption { get; init; }
        public bool Finished { get; init; }

        /// <summary>The condition of an <c>if</c> of an event: read once, when the event comes to it, so it may roll</summary>
        public bool Rolls { get; init; }
        public ScriptScope? Scope { get; init; }
        public string[] Pieces { get; init; } = [];
        public Asked Asked { get; init; } = new();

        /// <summary>
        /// The saved names asked on the way to this line: by the <c>if</c>s it stands in, and by those before it that end the event, with what each holds there (yes 1, no 0, else -1).
        /// A <c>pay</c> that changes one marks itself as given
        /// </summary>
        public (string Name, int Holds)[] Guards { get; init; } = [];
    }

    /// <summary>Whether an event looked at what the player did, before it pays</summary>
    private sealed class Asked
    {
        public bool Done;
        public Token? Paid;

        /// <summary>The saved names of the condition that is read now, with what each holds when it is true (yes 1, no 0, else -1)</summary>
        public List<(string Name, int Holds)> Names { get; } = [];

        /// <summary>Behind an odd number of <c>not</c></summary>
        public bool Negated;
    }

    /// <summary>What can only be looked at when every step was read: <c>go ... and talk</c></summary>
    private readonly List<(Token At, int Step, string Person)> _talksOn = [];

    internal static readonly string[] EventWords = ["talk", "hand", "done", "path", "counted", "dismount", "placed", "logout"], BrokenWords = ["dismount", "placed", "logout"];

    private void StepEvents(ScriptStep step, List<Node> body)
    {
        var events = body.Where(n => n.Head[0].Is("on")).ToList();
        if (events.Count > MaxEvents) Fault(events[MaxEvents].Head[0], ContentCodes.OverLimit, $"a step has {MaxEvents} events at most.");
        foreach (var node in body.Where(n => n.Head[0].Is("limit") && step.Limit is not null))
        {
            Try(() =>
            {
                step.Limit!.Then = Acts(Block(node), new Context(step));
                if (!Moves(step.Limit.Then)) Fault(node.Head[0], "dead_end", "'limit' must leave the step whatever happens: end it with 'go' or 'finish'.");
            });
        }

        foreach (var node in body.Where(n => n.Head[0].Is("note"))) Try(() => Note(step, node));
        foreach (var node in events)
        {
            Try(() =>
            {
                var w = new Words(node.Head);
                w.Need("on");
                var persons = new List<string>();
                var context = new Context(step);
                var kind = w.Of(TokenKind.Word, "what happens ('talk', 'hand', 'done', 'counted', 'path chosen', 'dismount', 'placed' or 'logout')");
                switch (kind.Text)
                {
                    case "talk":
                        while (true)
                        {
                            var person = w.Next("the name of the person");
                            Known(_npcs, person, "person");
                            if (persons.Contains(person.Text) || step.Talks.ContainsKey(person.Text)) throw new ScriptFault(person, ContentCodes.DuplicateName, $"the step '{step.Name}' has an 'on talk {person.Text}' already.");
                            persons.Add(person.Text);
                            if (!w.Take("or")) break;
                            w.Need("talk");
                        }

                        w.End();
                        foreach (var person in persons)
                        {
                            var asked = new Asked();
                            step.Talks[person] = []; // kept even when what is inside has a fault, so that nothing follows from it
                            step.Talks[person] = Acts(Block(node), context with { Person = person, Asked = asked });
                            if (step.Counts && asked is { Done: false, Paid: { } paid }) Fault(paid, "unguarded_prize", "this is paid without asking if the goals are done. Write 'if not done { ... stop }' before it.", warning: true);
                        }

                        break;
                    case "hand":
                        var what = w.Next("the name of the item");
                        var hand = new ScriptHand(OneItemOf(what, "handed over"), HandedTo(w));
                        w.End();
                        if (step.HandOf(hand.Person, hand.Item) is not null) throw new ScriptFault(what, ContentCodes.DuplicateName, $"the step '{step.Name}' has an 'on hand {what.Text} to {hand.Person}' already.");
                        step.Hands.Add(hand);
                        if (_taken.Add(hand.Item)) _places[$"/takes/{hand.Item}"] = ScriptReader.Place(what.Line, what.Column);
                        hand.Acts = Acts(Block(node), context with { Person = hand.Person });
                        break;
                    case "done":
                        w.End();
                        if (step.Done is not null) throw new ScriptFault(kind, ContentCodes.DuplicateName, $"the step '{step.Name}' has an 'on done' already.");
                        step.Done = [];
                        if (!step.Counts) throw new ScriptFault(kind, ContentCodes.BadValue, "this step has only a talk to do: it is never 'done'. Use 'on talk'.");
                        step.Done = Acts(Block(node), context);
                        if (!Moves(step.Done)) Fault(kind, "dead_end", "'on done' must leave the step whatever happens: end it with 'go' or 'finish'.");
                        break;
                    case "counted":
                        var hunt = w.Next("the name of the goal");
                        w.End();
                        if (Known(_goals, hunt, "goal") is var (of, counts) && (of != step || counts.Kind is not (GoalKind.Kill or GoalKind.Arrive))) throw new ScriptFault(hunt, ContentCodes.BadValue, $"'{hunt.Text}' is not a 'kill' or an 'arrive' goal of this step.");
                        if (!step.Counted.TryAdd(hunt.Text, [])) throw new ScriptFault(hunt, ContentCodes.DuplicateName, $"the step '{step.Name}' has an 'on counted {hunt.Text}' already.");
                        step.Counted[hunt.Text] = Acts(Block(node), context with { Counted = true });
                        break;
                    case "dismount" or "placed" or "logout":
                        List<string> whats = [];
                        for (var way = kind; ; way = w.Of(TokenKind.Word, "'dismount', 'placed' or 'logout'"))
                        {
                            if (!BrokenWords.Contains(way.Text)) throw Unknown(way, BrokenWords, "one block may be for 'dismount', 'placed' and 'logout' together, and for nothing else.");
                            if (!step.Broken.TryAdd(way.Text, [])) throw new ScriptFault(way, ContentCodes.DuplicateName, $"the step '{step.Name}' has an 'on {way.Text}' already.");
                            whats.Add(way.Text);
                            if (!w.Take("or")) break;
                        }

                        w.End();
                        var broken = Acts(Block(node), context with { Broken = true });
                        foreach (var each in whats) step.Broken[each] = broken;
                        // asked again at his next login, when the server stopped before he could leave: so it must not find him in the same step twice
                        if (whats.Contains("logout") && !Moves(broken)) Fault(kind, "dead_end", "'on logout' must leave the step whatever happens: end it with 'go'.");
                        break;
                    case "path":
                        w.Need("chosen");
                        w.End();
                        if (step.PathChosen is not null) throw new ScriptFault(kind, ContentCodes.DuplicateName, $"the step '{step.Name}' has an 'on path chosen' already.");
                        step.PathChosen = [];
                        step.PathChosen = Acts(Block(node), context);
                        break;
                    default:
                        throw Unknown(kind, EventWords, $"nothing called '{kind.Text}' happens in a step. There are 'on talk captain', 'on hand claw to captain', 'on done', 'on counted wolves', 'on path chosen', 'on dismount', 'on placed' and 'on logout'.");
                }
            });
        }
    }

    private readonly List<ScriptUse> _uses = [];

    /// <summary><c>on use stone { }</c>: what the item does, in the place of its own use</summary>
    private void Use(Node node)
    {
        var w = new Words(node.Head);
        w.Need("on");
        var use = w.Of(TokenKind.Word, "'use'");
        if (!use.Is("use")) throw new ScriptFault(use, ContentCodes.BadValue, $"only 'on use' stands at the top of the file. Put 'on {use.Text}' inside a step.");
        var name = w.Next("the name of the item");
        var item = OneItemOf(name, "used");
        w.End();
        if (_uses.Exists(u => u.Item == item)) throw new ScriptFault(name, ContentCodes.DuplicateName, $"the quest has an 'on use {name.Text}' already.");
        if (_taken.Add(item)) _places[$"/takes/{item}"] = ScriptReader.Place(name.Line, name.Column);
        _uses.Add(new ScriptUse(item, name.Text, Acts(Block(node), new Context(null) { Person = "", Use = true })));
    }

    private string HandedTo(Words w)
    {
        w.Need("to");
        var person = w.Next("the name of the person");
        Known(_npcs, person, "person");
        return person.Text;
    }

    /// <summary><c>note "Voltar daqui a {left:ready_at}" | "Back in {left:ready_at}" if now &lt; ready_at</c></summary>
    private void Note(ScriptStep step, Node node)
    {
        var w = new Words(node.Head);
        w.Need("note");
        var at = w.Peek;
        var text = Text(w, TextUse.Step, $"{step.Name}.note{step.Notes.Count + 1}.step");
        if (text.ByClass is not null || text.ByKingdom is not null || text.Args.Length > 1) throw new ScriptFault(at, ContentCodes.BadValue, "a note has one text, the same for everybody, and names one thing that changes at most.");
        if (!text.Key.EndsWith(".step", StringComparison.Ordinal)) throw new ScriptFault(at, "bad_name", "write the text of a note itself, or give it a key that ends in '.step'.");
        w.Need("if");
        step.Notes.Add(new ScriptNote(text, Condition(w, new Context(step))));
        Closed(w, node);
    }

    internal static readonly string[] ActWords = ["tell", "page", "choose", "again", "if", "set", "add", "go", "stop", "finish", "pay", "together", "open", "input", "train"], UseWords = ["tell", "page", "choose", "again", "if", "stop", "input", "train"];

    /// <summary>The statements of a block. A fault in one leaves it out and the others are read</summary>
    private Act[] Acts(List<Node> nodes, Context context)
    {
        var acts = new List<Act>(nodes.Count);
        foreach (var node in nodes)
        {
            if (_tooLong) break;
            if (Ends(acts))
            {
                Fault(node.Head[0], "never_reached", "nothing here ever happens: the line above ends the event.");
                break;
            }

            var finished = context.Finished || acts.Exists(a => a is PayAct { Finishes: true });
            Try(() => Statement(node, context with { Finished = finished }, acts));
            if (acts.Count > 0 && acts[^1] is IfAct asks && (Ends(asks.Then) || Ends(asks.Else))) context = context with { Guards = [.. context.Guards, .. Ends(asks.Then) ? Otherwise(asks.Asks) : asks.Asks] };
            if (acts.Count > 0 && acts[^1] is ChooseSkillAct) context = context with { Skill = true };
            if (_acts > MaxActs && !_tooLong)
            {
                _tooLong = true;
                Fault(node.Head[0], ContentCodes.OverLimit, $"the quest is too long: with its pieces copied it does more than {MaxActs} things.");
            }
        }

        return [.. acts];
    }

    /// <summary>What the names hold when the condition is false</summary>
    private static IEnumerable<(string, int)> Otherwise((string Name, int Holds)[] asks) => asks.Select(a => (a.Name, a.Holds < 0 ? -1 : 1 - a.Holds));

    private static bool Ends(IReadOnlyList<Act> acts) => acts.Count > 0 && acts[^1] switch
    {
        GoAct or StopAct or AgainAct => true,
        PayAct { Go: >= 0 } => true,
        IfAct i => Ends(i.Then) && Ends(i.Else),
        ChooseAct c => c.Options.All(o => Ends(o.Then)),
        _ => false,
    };

    /// <summary>The words of a line with what the piece was given in the place of its names</summary>
    private List<Token> Given(List<Token> head, ScriptScope? scope)
    {
        if (scope is null) return head;
        var size = 0; // counted before anything is copied: what a piece is given may hold what another was given, so it multiplies
        foreach (var t in head) size += t.Kind == TokenKind.Word && scope.Given.TryGetValue(t.Text, out var words) ? words.Count : 1;
        if (size > MaxLineWords) throw new ScriptFault(head[0], ContentCodes.OverLimit, $"this line has {size} words with its pieces filled in; {MaxLineWords} is the most.");
        Spend(size, head[0]);
        var into = new List<Token>(head.Count);
        foreach (var t in head)
        {
            if (t.Kind == TokenKind.Word && scope.Given.TryGetValue(t.Text, out var given)) into.AddRange(given);
            else into.Add(t.Kind == TokenKind.Text ? t with { Scope = scope } : t);
        }

        return into;
    }

    /// <summary>Counts the words read with the pieces filled in: a short file must not become a long work</summary>
    private void Spend(int words, Token at)
    {
        _words += words;
        if (_words <= MaxWords) return;
        _words = MaxWords; // every line that follows stops here too
        _tooLong = true;
        throw new ScriptFault(at, ContentCodes.OverLimit, $"the quest is too long: with its pieces filled in it has more than {MaxWords} words.");
    }

    private bool _skill; // the line that is read may say {skill}: one was chosen before it

    private void Statement(Node node, Context c, List<Act> into)
    {
        _acts++;
        _skill = c.Skill;
        var w = new Words(Given(node.Head, c.Scope), node.Head[0]);
        var first = w.Next("a word");
        if (first.Kind != TokenKind.Word) throw new ScriptFault(first, "syntax", "a line begins with a word, or with the name of who speaks: captain: \"...\" | \"...\".");
        var line = first.Line;

        if (w.Peek?.Is(":") == true)
        {
            Known(_npcs, first, "person");
            w.Need(":");
            if (c.Use) throw new ScriptFault(first, "no_talk", "nobody is there when he uses an item: write 'tell'.");
            if (c.Person is "") throw new ScriptFault(first, "no_talk", "this quest comes by itself, so nobody is there: write 'tell'.");
            if (c.Person is { } person && person != first.Text) throw new ScriptFault(first, "wrong_person", $"the player is talking to '{person}' here, not to '{first.Text}'.");
            into.Add(new SayAct(line, Speech(w)));
            Closed(w, node);
            return;
        }

        if (w.Peek?.Is("(") == true && first.Text != "if")
        {
            Call(first, w, node, c, into);
            return;
        }

        if (!ActWords.Contains(first.Text)) throw Unknown(first, _npcs.ContainsKey(first.Text) ? [] : ActWords, _npcs.ContainsKey(first.Text) ? $"after the name of who speaks comes ':'. Write {first.Text}: \"...\" | \"...\"." : $"'{first.Text}' is not something an event does.");
        if (c.Finished && first.Text is not ("tell" or "page" or "if" or "stop")) throw new ScriptFault(first, "after_finish", "the quest has ended here: after 'finish' there are only lines to say.");
        if (c.Offer && first.Text is not ("tell" or "page" or "if" or "stop")) throw new ScriptFault(first, ContentCodes.BadValue, "an offer only says things, and 'stop' ends it with no question. What happens when the player accepts goes in 'on accept'.");
        if (c.Counted && first.Text is not ("tell" or "if")) throw new ScriptFault(first, ContentCodes.BadValue, "'on counted' happens at every kill, so it only says things: 'tell' and 'if'. What happens at the last one goes in 'on done'.");
        if (c.Broken && first.Text is not ("tell" or "if" or "set" or "add" or "go" or "stop")) throw new ScriptFault(first, ContentCodes.BadValue, "nothing is paid or asked when he gets off, is put somewhere or leaves: there are 'tell', 'set', 'add', 'go', 'if' and 'stop'.");
        if (c.Use && !UseWords.Contains(first.Text)) throw new ScriptFault(first, ContentCodes.BadValue, $"'{first.Text}' cannot stand in an 'on use'. There are {string.Join(", ", UseWords.Select(x => $"'{x}'"))}.");
        switch (first.Text)
        {
            case "tell":
                into.Add(new SayAct(line, Speech(w)));
                Closed(w, node);
                break;
            case "page":
                if (c.Person is null) throw new ScriptFault(first, "no_talk", "nobody is talking here, so there are no pages.");
                into.Add(new PageAct(line));
                Closed(w, node);
                break;
            case "stop":
                into.Add(new StopAct(line));
                Closed(w, node);
                break;
            case "again":
                if (!c.InOption) throw new ScriptFault(first, ContentCodes.BadValue, "'again' asks a question again: it stands inside an 'option'.");
                into.Add(new AgainAct(line));
                Closed(w, node);
                break;
            case "choose" when w.Take("skill"):
                if (!c.Use) throw new ScriptFault(first, ContentCodes.BadValue, "'choose skill' stands in an 'on use': the training takes the item he used.");
                if (c.Skill) throw new ScriptFault(first, ContentCodes.DuplicateName, "he chose a skill already.");
                into.Add(new ChooseSkillAct(line, Speech(w), Otherwise(w, node, c)));
                break;
            case "train":
                w.Need("skill");
                if (!c.Skill) throw new ScriptFault(first, ContentCodes.MissingField, NoSkill);
                into.Add(new TrainSkillAct(line, Otherwise(w, node, c)));
                break;
            case "input":
                NeedsTalk(first, c);
                var typed = w.Of(TokenKind.Text, "the word he has to write, between quotes");
                if (typed.Text.Length > QuestTexts.OptionMax || string.IsNullOrWhiteSpace(typed.Text)) throw new ScriptFault(typed, ContentCodes.BadValue, $"the word he has to write has 1 to {QuestTexts.OptionMax} letters.");
                into.Add(new InputAct(line, typed.Text, Otherwise(w, node, c)));
                break;
            case "choose":
                Choose(first, w, node, c, into);
                break;
            case "if":
                into.Add(If(w, node, c, 1));
                break;
            case "set" or "add":
                if (w.Peek?.Is("skill_path") == true) SetPath(first, w, node, c, into);
                else
                {
                    into.Add(Set(first, w));
                    Closed(w, node);
                }

                break;
            case "go":
                var (step, talk) = Go(w, c);
                into.Add(new GoAct(line, step, talk));
                Closed(w, node);
                break;
            case "finish":
                if (c.Accept) throw new ScriptFault(first, ContentCodes.BadValue, "a quest cannot end where it begins: use 'go'.");
                into.Add(Paid(first, w.Peek is null ? null : Mark(w), node, c));
                break;
            case "together":
                w.End();
                into.Add(Paid(first, null, node, c));
                break;
            case "pay":
                if (c.Accept) throw new ScriptFault(first, ContentCodes.BadValue, "nothing is paid for accepting a quest.");
                into.Add(Paid(first, Mark(w), node, c));
                break;
            case "open":
                w.Need("skill_path");
                w.Need("window");
                NeedsTalk(first, c);
                if (!w.Take("otherwise")) throw new ScriptFault(first, ContentCodes.MissingField, "not every client has the window: write 'open skill_path window otherwise {' and ask in the talk.");
                w.End();
                if (node.Next is { } extra) throw new ScriptFault(extra.Head[0], "syntax", $"'{extra.Head[0].Text}' does not belong here.");
                into.Add(new OpenPathAct(line, Acts(Block(node), c)));
                break;
        }
    }

    private const string NoSkill = "no skill was chosen before this line: write 'choose skill' above it.";

    /// <summary><c>otherwise { }</c> at the end of a line, or nothing</summary>
    private Act[]? Otherwise(Words w, Node node, Context c)
    {
        if (!w.Take("otherwise"))
        {
            Closed(w, node);
            return null;
        }

        w.End();
        if (node.Next is { } next) throw new ScriptFault(next.Head[0], "syntax", $"'{next.Head[0].Text}' does not belong here.");
        return Acts(Block(node), c);
    }

    /// <summary>The name of a payment, and what is saved of it, so that it is paid once</summary>
    private string Mark(Words w)
    {
        var name = w.Of(TokenKind.Word, "the name of the payment");
        if (name.Text.Length > ScriptReader.MaxName) throw new ScriptFault(name, "bad_name", $"a name has {ScriptReader.MaxName} letters at most.");
        var mark = "paid_" + name.Text;
        if (w.Take("saved"))
        {
            w.Need("as");
            mark = w.Of(TokenKind.Word, "the saved name of the mark").Text;
            CheckName(w.Last, API.Core.Models.QuestState.MaxNameLength);
            if (_saved.ContainsKey(mark) || _goals.ContainsKey(mark)) throw new ScriptFault(w.Last, ContentCodes.DuplicateName, $"'{mark}' is already a variable or a goal.");
        }

        if (w.Peek?.Is("was") == true && w.After?.Is("paid") == true && w.Third?.Is("when") == true) PaidWhen(w, mark);
        else if (w.Take("was"))
        {
            var paid = "paid_";
            if (w.Take("saved"))
            {
                w.Need("as");
                paid = ""; // the old payment had given its mark a name
            }

            if (_marks.ContainsKey(mark)) w.Of(TokenKind.Word, "the name it had before"); // a piece that is used twice
            else Was(w, mark, paid);
        }

        w.End();
        if (_marks.TryGetValue(mark, out var other) && other != (name.Line, name.Column)) throw new ScriptFault(name, ContentCodes.DuplicateName, $"the payment '{name.Text}' is already on line {other.Item1}: each has a name of its own, because it is paid once.");
        _marks[mark] = (name.Line, name.Column);
        return mark;
    }

    private readonly List<ScriptPaidWhen> _paidWhen = [];

    /// <summary><c>was paid when step > 2 and c2 is 1</c>: it was paid before it had this name, and these numbers, saved then, say so</summary>
    private void PaidWhen(Words w, string mark)
    {
        w.Need("was");
        w.Need("paid");
        w.Need("when");
        var when = new List<(string, int, bool)>();
        do
        {
            var flag = w.Of(TokenKind.Word, "the saved name it was told by");
            if (IsSaved(flag.Text)) throw new ScriptFault(flag, ContentCodes.DuplicateName, $"'{flag.Text}' is still a name of this quest, so it does not say what was paid before.");
            var above = w.Take(">");
            if (!above) w.Need("is");
            when.Add((flag.Text, w.Number("what it held", 0, int.MaxValue), above));
        }
        while (w.Take("and"));
        if (!_marks.ContainsKey(mark)) _paidWhen.Add(new ScriptPaidWhen(mark, [.. when])); // else a piece that is used twice
    }

    private readonly HashSet<string> _paidAs = new(StringComparer.Ordinal); // a piece that is used twice with the same words pays the same
    private readonly Dictionary<string, (int, int)> _marks = new(StringComparer.Ordinal);

    private static void NeedsTalk(Token at, Context c)
    {
        if (c.Person is null) throw new ScriptFault(at, "no_talk", "nobody is talking to the player here, so nothing can be asked. Ask in an 'on talk'.");
    }

    private static void Closed(Words w, Node node)
    {
        w.End();
        NoBlock(node);
        if (node.Next is { } next) throw new ScriptFault(next.Head[0], "syntax", $"'{next.Head[0].Text}' does not belong here.");
    }

    private void Call(Token name, Words w, Node node, Context c, List<Act> into)
    {
        var piece = Known(_pieces, name, "piece");
        _called.Add(name.Text);
        if (c.Pieces.Contains(name.Text)) throw new ScriptFault(name, "circular", $"the piece '{name.Text}' uses itself.");
        if (c.Pieces.Length == ScriptReader.MaxDepth) throw new ScriptFault(name, ContentCodes.TooDeep, $"pieces inside pieces go {ScriptReader.MaxDepth} deep at most.");
        w.Need("(");
        var given = new List<List<Token>>();
        if (!w.Take(")"))
        {
            var one = new List<Token>();
            given.Add(one);
            while (true)
            {
                var t = w.Next("')'");
                if (t.Is(")")) break;
                if (t.Is(",")) given.Add(one = []);
                else one.Add(t);
            }
        }

        Closed(w, node);
        if (given.Count != piece.Names.Length || given.Exists(g => g.Count == 0))
            throw new ScriptFault(name, ContentCodes.BadValue, piece.Names.Length == 0 ? $"the piece '{name.Text}' takes nothing: write {name.Text}()." : $"the piece '{name.Text}' takes {piece.Names.Length}: {name.Text}({string.Join(", ", piece.Names)}).");
        var scope = new ScriptScope(piece.Names.Zip(given).ToDictionary(x => x.First, x => x.Second, StringComparer.Ordinal));
        into.AddRange(Acts(piece.Node.Body!, c with { Scope = scope, Pieces = [.. c.Pieces, name.Text] }));
    }

    private void Choose(Token first, Words w, Node node, Context c, List<Act> into)
    {
        NeedsTalk(first, c);
        w.End();
        if (node.Next is { } next) throw new ScriptFault(next.Head[0], "syntax", $"'{next.Head[0].Text}' does not belong here.");
        var options = new List<ScriptOption>();
        var body = Block(node);
        for (var i = 0; i < body.Count; i++)
        {
            var (line, last) = (body[i], i == body.Count - 1);
            Try(() =>
            {
                var o = new Words(Given(line.Head, c.Scope), line.Head[0]);
                var word = o.Next("'option'");
                if (!word.Is("option")) throw Unknown(word, ["option"], "a 'choose' holds only options: option \"...\" | \"...\" {");
                if (line.Next is { } after) throw new ScriptFault(after.Head[0], "syntax", $"'{after.Head[0].Text}' does not belong here.");
                _skill = c.Skill;
                var text = Text(o, TextUse.Option);
                ScriptValue? when = null;
                if (o.Peek is { } at && o.Take("if"))
                {
                    if (last) throw new ScriptFault(at, "way_out", "the last option is always there: it is what closing the window answers.");
                    when = Condition(o, c);
                }

                o.End();
                var acts = Acts(Block(line), c with { InOption = true });
                if (last && Changes(acts) is { } change) Fault(change, 1, "way_out", "the last option is what closing the window answers, so it must change nothing. Put another option last.");
                options.Add(new ScriptOption(text, when, acts));
            });
        }

        if (body.Count is < 2 or > 5) throw new ScriptFault(first, ContentCodes.BadValue, "a question has 2 to 5 options.");
        into.Add(new ChooseAct(first.Line, [.. options]));
    }

    /// <summary>The line of the first thing that is not only said, or null</summary>
    private static int? Changes(Act[] acts)
    {
        foreach (var act in acts)
        {
            var found = act switch
            {
                SetAct or GoAct or PayAct or SetPathAct or OpenPathAct or TrainSkillAct => act.Line,
                IfAct i => Changes(i.Then) ?? Changes(i.Else),
                ChooseAct ch => ch.Options.Select(o => Changes(o.Then)).FirstOrDefault(l => l is not null),
                _ => (int?)null,
            };
            if (found is not null) return found;
        }

        return null;
    }

    private IfAct If(Words w, Node node, Context c, int links)
    {
        var line = w.Last.Line;
        c.Asked.Names.Clear();
        c.Asked.Negated = false;
        var when = Condition(w, c with { Rolls = true });
        (string, int)[] asks = [.. c.Asked.Names];
        w.End();
        var then = Acts(Block(node), c with { Guards = [.. c.Guards, .. asks] });
        c = c with { Guards = [.. c.Guards, .. Otherwise(asks)] };
        Act[] otherwise = [];
        if (node.Next is { } next)
        {
            var e = new Words(Given(next.Head, c.Scope), next.Head[0]);
            if (!e.Take("else")) throw new ScriptFault(next.Head[0], "syntax", "after an 'if' comes 'else', not 'otherwise'.");
            if (e.Take("if"))
            {
                if (links == 20) throw new ScriptFault(next.Head[0], ContentCodes.OverLimit, "an 'if' has 20 'else if' at most.");
                otherwise = [If(e, next, c, links + 1)];
            }
            else
            {
                e.End();
                otherwise = Acts(Block(next), c);
                if (next.Next is { } more) throw new ScriptFault(more.Head[0], "syntax", $"'{more.Head[0].Text}' does not belong here.");
            }
        }

        return new IfAct(line, when, then, otherwise) { Asks = asks };
    }

    private (int Step, bool Talk) Go(Words w, Context c)
    {
        var name = w.Of(TokenKind.Word, "the name of the step");
        if (name.Text == "start") return (GoAct.Beginning, false);
        var step = _steps.Find(s => s.Name == name.Text) ?? throw Unknown(name, _steps.Select(s => s.Name), $"there is no step called '{name.Text}' in this quest.");
        if (!w.Take("and")) return (step.Index, false);
        w.Need("talk");
        if (c.Person is null or "") throw new ScriptFault(name, "no_talk", "nobody is talking to the player here: write 'go' without 'and talk'.");
        _talksOn.Add((name, step.Index, c.Person));
        return (step.Index, true);
    }

    /// <summary><c>set way to bait</c>, <c>add 1 to tries</c></summary>
    private SetAct Set(Token first, Words w)
    {
        if (w.Peek is { } peek && _server.ContainsKey((first.Text == "add" ? w.Third : peek)?.Text ?? "")) throw new ScriptFault(first, ContentCodes.BadValue, "a number of the server is only added to, inside 'finish' or 'pay': add 1 to bells.");
        if (first.Text == "add")
        {
            var by = w.Number("how many", 1, 10_000);
            w.Need("to");
            var to = w.Next("the name of the variable");
            if (_goals.TryGetValue(to.Text, out var goal))
            {
                if (goal.Goal.Kind is not (GoalKind.Count or GoalKind.Hand)) throw new ScriptFault(to, ContentCodes.BadValue, $"'{to.Text}' counts by itself. Only a 'count' or a 'hand' goal is raised by the script.");
                return new SetAct(first.Line, to.Text, by, true, 0, goal.Goal.Count);
            }

            var number = Known(_saved, to, "variable");
            if (number.Yang) throw OnlyTaken(to);
            if (number.Time) throw new ScriptFault(to, ContentCodes.BadValue, $"'{to.Text}' is a moment: write 'set {to.Text} to now + 2 hours'.");
            if (number.Words is not null) throw new ScriptFault(to, ContentCodes.BadValue, $"'{to.Text}' is not a number: use 'set {to.Text} to ...'.");
            return new SetAct(first.Line, to.Text, by, true, number.Min, number.Max);
        }

        var name = w.Next("the name of the variable");
        var variable = Known(_saved, name, "variable");
        if (variable.Limit) throw new ScriptFault(name, ContentCodes.BadValue, $"'{name.Text}' is the end of a 'limit': it is set when the step begins.");
        if (variable.Yang) throw OnlyTaken(name);
        w.Need("to");
        if (variable.Time)
        {
            if (w.Take("none")) return new SetAct(first.Line, name.Text, 0, false, 0, int.MaxValue);
            var (low, high, unit) = AfterNow(w, name.Text);
            return new SetAct(first.Line, name.Text, low * unit, false, 0, int.MaxValue) { FromNow = true, Draw = high > low ? (low, high, unit) : null };
        }

        if (variable.Words is null) return new SetAct(first.Line, name.Text, w.Number($"'{name.Text}'", variable.Min, variable.Max), false, variable.Min, variable.Max);
        var word = w.Of(TokenKind.Word, $"what '{name.Text}' holds");
        if (!variable.Words.TryGetValue(word.Text, out var value)) throw Unknown(word, variable.Words.Keys, $"'{name.Text}' cannot be '{word.Text}'. It is {string.Join(", ", variable.Words.Keys)}.");
        return new SetAct(first.Line, name.Text, value, false, variable.Min, variable.Max);
    }

    private static ScriptFault OnlyTaken(Token name) => new(name, ContentCodes.BadValue, $"'{name.Text}' is yang that was taken: only 'take 100 yang into {name.Text}' sets it.");

    /// <summary>The longest wait a script may set, in days: what is longer is a mistake in the number</summary>
    private const int MaxDays = 60;

    /// <summary><c>now</c>, <c>now + 22 hours</c>, <c>now + 12 to 24 hours</c>: how long after now</summary>
    private static (int Low, int High, int Unit) AfterNow(Words w, string name)
    {
        var now = w.Next("'now'");
        if (!now.Is("now")) throw new ScriptFault(now, ContentCodes.BadValue, $"'{name}' is a moment: write 'set {name} to now + 2 hours', 'set {name} to now' or 'set {name} to none'.");
        return w.Take("+") ? Durations(w) : default;
    }

    /// <summary><c>22 hours</c>, in seconds</summary>
    private static int Duration(Words w) =>
        Durations(w) is var (low, high, unit) && low == high ? low * unit : throw new ScriptFault(w.Last, ContentCodes.BadValue, "a step lasts one time and not 'from ... to ...'.");

    /// <summary><c>22 hours</c>, or <c>12 to 24 hours</c>: the least, the most and the seconds of the unit</summary>
    private static (int Low, int High, int Unit) Durations(Words w)
    {
        var low = w.Number("how long", 1, MaxDays * 24 * 60);
        var high = w.Take("to") ? w.Number("the longest", 1, MaxDays * 24 * 60) : low;
        if (high < low) throw new ScriptFault(w.Last, ContentCodes.BadValue, "the longest time comes last: 12 to 24 hours.");
        var unit = w.Of(TokenKind.Word, "'minutes', 'hours' or 'days'");
        var each = unit.Text switch
        {
            "minute" or "minutes" => 60,
            "hour" or "hours" => 3600,
            "day" or "days" => 86400,
            _ => throw Unknown(unit, ["minutes", "hours", "days"], "a time is counted in 'minutes', 'hours' or 'days'."),
        };
        return high * (long)each <= MaxDays * 86400L ? (low, high, each) : throw new ScriptFault(unit, ContentCodes.OverLimit, $"a time has {MaxDays} days at most.");
    }

    private void SetPath(Token first, Words w, Node node, Context c, List<Act> into)
    {
        if (first.Text == "add") throw new ScriptFault(first, "syntax", "write 'set skill_path to a' or 'b'.");
        NeedsTalk(first, c);
        w.Need("skill_path");
        w.Need("to");
        var path = w.Next("'a' or 'b'");
        if (!path.Is("a") && !path.Is("b")) throw new ScriptFault(path, ContentCodes.BadValue, "a skill path is 'a' or 'b'.");
        Act[]? otherwise = null;
        if (w.Take("otherwise")) otherwise = Acts(Block(node), c);
        else NoBlock(node);
        w.End();
        if (node.Next is { } next) throw new ScriptFault(next.Head[0], "syntax", $"'{next.Head[0].Text}' does not belong here.");
        into.Add(new SetPathAct(first.Line, (byte)(path.Text == "a" ? 1 : 2), otherwise));
    }

    // ---- what is paid

    internal static readonly string[] PayWords = ["experience", "yang", "item", "horse", "give", "bonus", "boost", "take", "set", "add", "notice", "go"], TogetherWords = ["take", "set", "add", "go"];

    /// <summary>The most of one item that one payment takes</summary>
    private const int MaxTaken = 255;

    /// <summary>The most one payment adds to a number of the server</summary>
    private const int MaxServerAdd = 10;

    private const int MaxBoostSeconds = 24 * 3600;

    private PayAct Paid(Token first, string? mark, Node node, Context c)
    {
        uint yang = 0, yangFrom = 0, experience = 0, experienceFrom = 0;
        var (percent, ofLevel, level) = (0, 0, 0);
        ScriptText? notice = null;
        var adds = new List<(string, int)>();
        var items = new List<ItemDef>();
        var sets = new List<SetAct>();
        var takes = new List<(uint[] Items, int Count)>();
        var bonuses = new List<ScriptBonus>();
        var boosts = new List<ScriptBoost>();
        var (go, cost) = (-1, 0u);
        var together = first.Is("together");
        var (horse, next1, talks) = ((byte)0, false, false);
        string? back = null, keptIn = null;
        ScriptPick? pick = null;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var line in Block(node))
        {
            Try(() =>
            {
                _acts++;
                var w = new Words(Given(line.Head, c.Scope), line.Head[0]);
                var word = w.Next(together ? "what is taken" : "what is given");
                if (together && !TogetherWords.Contains(word.Text)) throw Unknown(word, TogetherWords, $"'{word.Text}' cannot stand in 'together': it holds 'take' and, with it, 'set', 'add' and 'go'. Prizes are in 'pay' and 'finish'.");
                switch (word.Text)
                {
                    case "take":
                        NeedsTalk(word, c);
                        var many = w.Number("how many", 1, int.MaxValue);
                        var what = w.Next("the name of the item, or 'yang'");
                        if (!seen.Add($"take {what.Text}")) throw new ScriptFault(what, ContentCodes.DuplicateName, $"'take ... {what.Text}' is there twice.");
                        if (what.Is("yang"))
                        {
                            cost = (uint)many;
                            if (!w.Take("into")) break;
                            var into = w.Next("the name of the saved yang");
                            // a payment that was paid is skipped and what it sets is not: it would remember yang that was never taken
                            if (!together) throw new ScriptFault(into, ContentCodes.BadValue, "'into' stands in a 'together': there the yang is taken each time.");
                            if (!Known(_saved, into, "variable").Yang) throw new ScriptFault(into, ContentCodes.BadValue, $"'{into.Text}' does not hold yang. Write 'saved {into.Text} yang' at the top.");
                            keptIn = into.Text;
                        }
                        else if (many > MaxTaken) throw new ScriptFault(word, ContentCodes.OverLimit, $"{MaxTaken} of an item is the most that is taken at once.");
                        else takes.Add((Known(_items, what, "item"), many));
                        break;
                    case "horse":
                        if (horse > 0 || next1) throw new ScriptFault(word, ContentCodes.DuplicateName, "'horse' is there twice.");
                        w.Need("level");
                        next1 = w.Take("next");
                        if (!next1) horse = (byte)w.Number("the level of the horse", 1, HorseRules.MaxLevel);
                        break;
                    case "give":
                        w.Need("back");
                        var kept = w.Next("the name of the saved yang");
                        if (!first.Is("finish")) throw new ScriptFault(word, ContentCodes.BadValue, "'give back' stands in a 'finish': the quest ends with it.");
                        if (back is not null) throw new ScriptFault(word, ContentCodes.DuplicateName, "'give back' is there twice.");
                        if (!Known(_saved, kept, "variable").Yang) throw new ScriptFault(kept, ContentCodes.BadValue, $"'{kept.Text}' does not hold yang. Write 'saved {kept.Text} yang' at the top.");
                        back = kept.Text;
                        sets.Add(new SetAct(word.Line, back, 0, false, 0, int.MaxValue)); // in the same unit: it goes back once
                        break;
                    case "bonus":
                        var kind = w.Of(TokenKind.Word, "the name of the bonus");
                        if (!ScriptBonus.Names.ContainsKey(kind.Text)) throw Unknown(kind, ScriptBonus.Names.Keys, $"there is no bonus '{kind.Text}'. There are {string.Join(", ", ScriptBonus.Names.Keys)}.");
                        if (mark is null) throw new ScriptFault(word, ContentCodes.MissingField, "a bonus lasts, so the server remembers what gave it: give this 'finish' a name, such as 'finish last_prize {'.");
                        if (!seen.Add($"bonus {kind.Text}")) throw new ScriptFault(kind, ContentCodes.DuplicateName, $"'bonus {kind.Text}' is there twice.");
                        bonuses.Add(new ScriptBonus(kind.Text, w.Number("the bonus", 1, 100_000)));
                        break;
                    case "boost":
                        var boosted = w.Of(TokenKind.Word, "the name of the bonus");
                        if (!ScriptBonus.Names.ContainsKey(boosted.Text)) throw Unknown(boosted, ScriptBonus.Names.Keys, $"there is no bonus '{boosted.Text}'. There are {string.Join(", ", ScriptBonus.Names.Keys)}.");
                        if (!seen.Add($"boost {boosted.Text}")) throw new ScriptFault(boosted, ContentCodes.DuplicateName, $"'boost {boosted.Text}' is there twice.");
                        var points = w.Number("the bonus", 1, 100_000);
                        w.Need("for");
                        var lasts = Duration(w);
                        if (lasts > MaxBoostSeconds) throw new ScriptFault(w.Last, ContentCodes.OverLimit, "a 'boost' lasts 24 hours at most.");
                        boosts.Add(new ScriptBoost(new ScriptBonus(boosted.Text, points), lasts));
                        break;
                    case "experience" or "yang":
                        if (!seen.Add(word.Text)) throw new ScriptFault(word, ContentCodes.DuplicateName, $"'{word.Text}' is there twice.");
                        var least = (uint)w.Number($"the {word.Text}", 1, int.MaxValue);
                        var amount = w.Take("to") ? (uint)w.Number($"the most {word.Text}", 1, int.MaxValue) : least;
                        if (amount < least) throw new ScriptFault(w.Last, ContentCodes.BadValue, $"the smaller number comes first: {word.Text} {amount} to {least}.");
                        if (word.Text == "yang")
                        {
                            (yangFrom, yang) = (amount > least ? least : 0, amount);
                            break;
                        }

                        experienceFrom = amount > least ? least : 0;
                        if (!w.Take("%")) experience = amount;
                        else
                        {
                            w.Need("of");
                            if (w.Take("level")) (ofLevel, level) = ((int)amount, w.Number("the level", 1, 250));
                            else if (w.Take("missing")) percent = (int)amount;
                            else throw new ScriptFault(w.Peek ?? w.Last, "syntax", "a part of the experience is '5% of missing', of what his own level still needs, or '5% of level 20', of all that this level needs.");
                            if (amount > 50) throw new ScriptFault(word, ContentCodes.OverLimit, $"a part of the {(level > 0 ? "experience of a level" : "missing experience")} goes from 1 to 50%.");
                        }

                        break;
                    case "item":
                        var count = w.Peek?.Kind == TokenKind.Word ? 1 : w.Number("how many", 1, 255);
                        var item = w.Next("the name of the item");
                        var numbers = Known(_items, item, "item");
                        var whom = w.Peek;
                        var (classes, paths) = For(w);
                        if (numbers.Length == 1) items.Add(new ItemDef(numbers[0], (byte)count, classes, paths));
                        else if (classes.Length > 0) throw new ScriptFault(whom, ContentCodes.BadValue, $"'{item.Text}' is already another item for each class: leave 'for' out.");
                        else
                        {
                            foreach (var of in numbers.Select((n, i) => (Item: n, Class: i / PathNames.Length, Path: PathNames[i % PathNames.Length])).GroupBy(x => (x.Class, x.Item)))
                                items.Add(new ItemDef(of.Key.Item, (byte)count, [ClassNames[of.Key.Class]], of.Count() == PathNames.Length ? [] : [.. of.Select(x => x.Path)]));
                        }

                        break;
                    case "add" when !together && _server.TryGetValue(w.Third?.Text ?? "", out var number):
                        var by = w.Number("what is added to a number of the server", 1, MaxServerAdd);
                        w.Need("to");
                        w.Next("the name of the number");
                        adds.Add((number.Number, by));
                        break;
                    case "notice":
                        if (notice is not null) throw new ScriptFault(word, ContentCodes.DuplicateName, "'notice' is there twice.");
                        notice = Text(w, TextUse.Notice);
                        break;
                    case "pick":
                        if (!c.Picks) throw new ScriptFault(word, ContentCodes.BadValue, "'pick' stands in the 'finish' of 'hunts': there the prize is drawn once, when the item is used, and saved.");
                        pick = Pick(word, w, line);
                        var parts = pick.Parts.SelectMany(p => p).ToArray();
                        (yang, experience) = (parts.Max(p => p.Yang), parts.Max(p => p.Experience));
                        items.AddRange(parts.SelectMany(p => p.Items));
                        return;
                    case "set" or "add":
                        sets.Add(Set(word, w));
                        break;
                    case "go":
                        if (first.Is("finish")) throw new ScriptFault(word, ContentCodes.BadValue, "'finish' ends the quest: there is no step to go to. Use 'pay' to pay in the middle.");
                        if (go >= 0) throw new ScriptFault(word, ContentCodes.DuplicateName, "'go' is there twice.");
                        (go, talks) = Go(w, c);
                        if (go == GoAct.Beginning) throw new ScriptFault(word, ContentCodes.BadValue, "'go start' stands in a line of its own, after the block.");
                        break;
                    default:
                        throw Unknown(word, PayWords, $"'{word.Text}' is not something that can be paid. There are 'experience', 'yang', 'item', 'horse level 1', 'horse level next', 'give back', 'bonus' and, with them, 'take', 'set', 'add', 'notice' and 'go'.");
                }

                Closed(w, line);
            });
        }

        Act[]? otherwise = null;
        if (node.Next is { } next)
        {
            var e = new Words(next.Head);
            if (!e.Take("otherwise")) throw new ScriptFault(next.Head[0], "syntax", $"after '{first.Text}' comes 'otherwise', not '{next.Head[0].Text}'.");
            e.End();
            otherwise = Acts(Block(next), c);
            if (next.Next is { } more) throw new ScriptFault(more.Head[0], "syntax", $"'{more.Head[0].Text}' does not belong here.");
        }

        if (together && takes.Count == 0 && cost == 0) throw new ScriptFault(first, ContentCodes.BadValue, "'together' takes something: write 'take 1 ...' in it. What only changes needs no 'together'.");
        if (!together && !sets.Exists(s => c.Guards.Any(g => g.Name == s.Flag && (s.Adds || g.Holds != s.Value)))) c.Asked.Paid ??= first;
        var pay = new PayAct(first.Line, mark, new RewardDef(yang, experience, [.. items], percent) { YangFrom = yangFrom, ExperienceFrom = experienceFrom, PercentOfLevel = ofLevel, OfLevel = level }, [.. sets], go, otherwise) { Adds = [.. adds], Notice = notice, Finishes = first.Is("finish"), Bonuses = [.. bonuses], Together = together, Takes = [.. takes], Cost = cost, Horse = horse, NextHorse = next1, GivesBack = back, KeepsIn = keptIn, Talks = talks, Pick = pick, Boosts = [.. boosts] };
        foreach (var number in takes.SelectMany(t => t.Items)) if (_taken.Add(number)) _places[$"/takes/{number}"] = ScriptReader.Place(first.Line, first.Column);
        if (!together && _paidAs.Add($"{pay.Line} {mark} {yangFrom} {yang} {experienceFrom} {experience} {percent} {ofLevel} {level} {horse} {next1} {cost} {back} {string.Join(',', items.Select(i => $"{i.Item}:{i.Count}:{string.Join('/', i.Classes)}:{string.Join('/', i.Paths)}"))} {string.Join(',', takes.Select(t => $"{string.Join('/', t.Items)}:{t.Count}"))} {string.Join(',', bonuses)}"))
        {
            _places[$"/pays/{_pays.Count}"] = ScriptReader.Place(first.Line, first.Column);
            _pays.Add(pay);
        }

        return pay;
    }

    /// <summary><c>for ninja path b</c>: who gets it, when not everybody does</summary>
    private static (string[] Classes, string[] Paths) For(Words w)
    {
        if (!w.Take("for")) return ([], []);
        var classes = OneOf(w, ClassNames, "class");
        return (classes, w.Take("path") ? OneOf(w, PathNames, "path") : []);
    }

    // ---- conditions: every answer is a number, and 0 is no

    internal static readonly string[] Facts = ["level", "class", "kingdom", "skill_path", "path_point", "done", "quest", "map", "has", "now", "chance", "horse_level", "horse_health", "horse_stamina", "mounted", "alignment", "skill_grade", "training_ready", "training_allowed", "training_cost", "trained"];
    private static readonly Dictionary<string, int> PathWords = new(StringComparer.Ordinal) { ["none"] = 0, ["a"] = 1, ["b"] = 2 };
    private static readonly Dictionary<string, int> ClassWords = ClassNames.Select((n, i) => (n, i)).ToDictionary(x => x.n, x => x.i, StringComparer.Ordinal);
    private static readonly Dictionary<string, int> KingdomWords = KingdomNames.Select((n, i) => (n, i)).ToDictionary(x => x.n, x => x.i + 1, StringComparer.Ordinal);

    private ScriptValue Condition(Words w, Context c) => Or(w, c, 0);

    private ScriptValue Or(Words w, Context c, int depth)
    {
        if (depth > ScriptReader.MaxDepth) throw new ScriptFault(w.Last, ContentCodes.TooDeep, $"brackets inside brackets go {ScriptReader.MaxDepth} deep at most.");
        var parts = new List<ScriptValue> { And(w, c, depth) };
        while (w.Take("or")) parts.Add(And(w, c, depth));
        if (parts.Count == 1) return parts[0];
        var all = parts.ToArray();
        return (q, r) =>
        {
            foreach (var p in all) if (p(q, r) != 0) return 1;
            return 0;
        };
    }

    private ScriptValue And(Words w, Context c, int depth)
    {
        var parts = new List<ScriptValue> { Not(w, c, depth) };
        while (w.Take("and")) parts.Add(Not(w, c, depth));
        if (parts.Count == 1) return parts[0];
        var all = parts.ToArray();
        return (q, r) =>
        {
            foreach (var p in all) if (p(q, r) == 0) return 0;
            return 1;
        };
    }

    private ScriptValue Not(Words w, Context c, int depth)
    {
        if (w.Take("not"))
        {
            if (w.Peek?.Is("not") == true) throw new ScriptFault(w.Peek, "syntax", "'not not' says nothing.");
            c.Asked.Negated = !c.Asked.Negated;
            var inner = Not(w, c, depth);
            c.Asked.Negated = !c.Asked.Negated;
            return (q, r) => inner(q, r) == 0 ? 1 : 0;
        }

        if (!w.Take("(")) return Compare(w, c);
        var value = Or(w, c, depth + 1);
        w.Need(")");
        return value;
    }

    /// <summary>What a name holds: yes or no, one of some words, a moment, or (none of them) a number</summary>
    private sealed record Holds(ScriptValue Value, bool YesNo = false, IReadOnlyDictionary<string, int>? Words = null, bool Time = false);

    private const string NotATime = "a moment is compared with 'now' or with another saved time, and with nothing else.";

    private ScriptValue Compare(Words w, Context c)
    {
        var name = w.Of(TokenKind.Word, "what is asked");
        if (name.Text == "quest")
        {
            var id = w.Of(TokenKind.Word, "the id of the quest").Text;
            w.Need("is");
            w.Need("done");
            _reads.Add(id);
            return (q, _) => q.IsDone(id) ? 1 : 0;
        }

        if (name.Text == "map")
        {
            w.Need("is");
            var away = w.Take("not");
            var map = w.Of(TokenKind.Word, "the name of the map, or of a place").Text;
            if (_spots.TryGetValue(map, out var place)) return (q, _) => q.IsOnTheMapOf(place) != away ? 1 : 0;
            _maps.Add(map);
            _places.TryAdd($"/maps/{map}", ScriptReader.Place(name.Line, name.Column));
            return (q, _) => q.Player.Map?.Name == map != away ? 1 : 0;
        }

        if (_periods.TryGetValue(name.Text, out var period))
        {
            w.Need("is");
            var over = w.Take("not");
            w.Need("on");
            return (q, r) => q.IsOn(period, r?.Now) != over ? 1 : 0;
        }

        if (name.Text == "chance")
        {
            var percent = w.Number("the chance", 1, 100);
            w.Need("%");
            if (!c.Rolls) throw new ScriptFault(name, ContentCodes.BadValue, "'chance' stands in the 'if' of an event: anywhere else it would be rolled again and again.");
            return (q, r) =>
            {
                if (r is not null) r.Rolled = true;
                return q.Player is World.Entities.PlayerEntity p && p.RollInclusive(1, 100) <= percent ? 1 : 0;
            };
        }

        if (name.Text == "has")
        {
            if (w.After?.Is("yang") == true)
            {
                var yang = w.Number("how much", 1, int.MaxValue);
                w.Need("yang");
                return (q, _) => q.Player.Player.Gold >= yang ? 1 : 0;
            }

            var count = w.Peek?.Kind == TokenKind.Word ? 1 : w.Number("how many", 1, 10_000);
            var items = Known(_items, w.Next("the name of the item"), "item");
            return (q, _) => q.Has(items) >= count ? 1 : 0;
        }

        var left = Holding(name, w, c);
        var sign = w.Peek;
        var not = false;
        if (left.Time && sign?.Text is not ("<" or "<=" or ">" or ">=")) throw new ScriptFault(name, ContentCodes.BadValue, "ask if a moment is before or after another: 'now < ready_at'.");
        if (w.Take("is")) not = w.Take("not");
        else if (sign is { Kind: TokenKind.Mark, Text: "<" or "<=" or ">" or ">=" })
        {
            w.Next("the sign");
            if (left.YesNo || left.Words is not null) throw new ScriptFault(sign, ContentCodes.BadValue, $"'{name.Text}' is not a number: ask with 'is' or 'is not'.");
        }
        else if (sign?.Is("=") == true) throw new ScriptFault(sign, "syntax", "to compare, write 'is'.");
        else
        {
            return left.YesNo ? left.Value
                : throw new ScriptFault(name, ContentCodes.BadValue, left.Words is null ? $"'{name.Text}' is a number: ask something of it, such as '{name.Text} > 0'." : $"ask what '{name.Text}' is: '{name.Text} is {left.Words.Keys.Last()}'.");
        }

        var value = left.Value;
        var right = w.Next("what it is compared with");
        ScriptValue other;
        if (left.Words is { } words || left.YesNo)
        {
            words = left.Words ?? YesNo;
            if (!words.TryGetValue(right.Text, out var n)) throw Unknown(right, words.Keys, $"'{name.Text}' is never '{right.Text}'. It is {string.Join(", ", words.Keys)}.");
            other = (_, _) => n;
            if (left.YesNo && (n == 0) != not && c.Asked.Names is [.., var (asked, holds)] && asked == name.Text) c.Asked.Names[^1] = (asked, 1 - holds);
        }
        else if (left.Time && right.Kind != TokenKind.Word) throw new ScriptFault(right, ContentCodes.BadValue, NotATime);
        else if (right.Kind == TokenKind.Number)
        {
            if (!int.TryParse(right.Text, out var n)) throw new ScriptFault(right, ContentCodes.OverLimit, "this number is too big.");
            other = (_, _) => n;
        }
        else
        {
            var held = Holding(right, w, c);
            if (held.Time != left.Time) throw new ScriptFault(right, ContentCodes.BadValue, NotATime);
            if (held.YesNo || held.Words is not null) throw new ScriptFault(right, ContentCodes.BadValue, $"'{right.Text}' is not a number.");
            other = held.Value;
        }

        return sign!.Text switch
        {
            "<" => (q, r) => value(q, r) < other(q, r) ? 1 : 0,
            "<=" => (q, r) => value(q, r) <= other(q, r) ? 1 : 0,
            ">" => (q, r) => value(q, r) > other(q, r) ? 1 : 0,
            ">=" => (q, r) => value(q, r) >= other(q, r) ? 1 : 0,
            _ when not => (q, r) => value(q, r) != other(q, r) ? 1 : 0,
            _ => (q, r) => value(q, r) == other(q, r) ? 1 : 0,
        };
    }

    private Holds Holding(Token name, Words w, Context c)
    {
        switch (name.Text)
        {
            case "level": return new Holds((q, _) => q.Player.Player.Level);
            case "class": return new Holds((q, _) => q.ClassIndex, Words: ClassWords);
            case "kingdom": return new Holds((q, _) => (int)q.Player.Player.Empire, Words: KingdomWords);
            case "skill_path": return new Holds((q, _) => (int)q.Player.Player.SkillGroup, Words: PathWords);
            case "horse_level": return new Holds((q, _) => q.Player.Player.HorseLevel);
            case "horse_health": return new Holds((q, _) => q.HorsePercent.Health);
            case "horse_stamina": return new Holds((q, _) => q.HorsePercent.Stamina);
            case "mounted": return new Holds((q, _) => q.Rides ? 1 : 0, YesNo: true);
            case "now": return new Holds((q, r) => r?.Now ?? q.Now, Time: true);
            case "alignment": return new Holds((q, _) => q.Alignment);
            case "training_ready": return new Holds((q, _) => q.TrainingReady ? 1 : 0, YesNo: true);
            case "skill_grade" or "training_allowed" or "training_cost" or "trained":
                if (!c.Skill) throw new ScriptFault(name, ContentCodes.MissingField, NoSkill);
                return name.Text switch
                {
                    "skill_grade" => new Holds((q, r) => q.GradeOf(r)),
                    "training_cost" => new Holds((_, r) => r?.Skill?.Cost?.Need ?? 0),
                    "training_allowed" => new Holds((_, r) => r?.Skill?.Cost is null ? 0 : 1, YesNo: true),
                    _ => new Holds((_, r) => r?.Trained == true ? 1 : 0, YesNo: true),
                };
            case "path_point": return new Holds((q, _) => q.HasPathPoint() ? 1 : 0, YesNo: true);
            case "done":
                if (c.Step is not { } step) throw new ScriptFault(name, ContentCodes.BadValue, "'done' is about the goals of a step, and there is no step here.");
                c.Asked.Done = true;
                if (w.Peek is { Kind: TokenKind.Word } goalName && _goals.TryGetValue(goalName.Text, out var one))
                {
                    w.Next("the goal");
                    return new Holds((q, r) => ScriptQuest.IsReached(q, r, one.Goal) ? 1 : 0, YesNo: true);
                }

                if (!step.Counts) throw new ScriptFault(name, ContentCodes.BadValue, "this step has only a talk to do: there is nothing that is 'done'.");
                return new Holds((q, r) => ScriptQuest.AllReached(q, r, step) ? 1 : 0, YesNo: true);
        }

        if (_goals.TryGetValue(name.Text, out var goal))
        {
            c.Asked.Done = true;
            return new Holds((q, r) => ScriptQuest.DoneOf(q, r, goal.Goal));
        }

        if (!_saved.TryGetValue(name.Text, out var variable))
            throw Unknown(name, Facts.Concat(_saved.Keys).Concat(_goals.Keys).Concat(_periods.Keys), $"there is nothing called '{name.Text}' to ask about.");
        c.Asked.Names.Add((name.Text, !ReferenceEquals(variable.Words, YesNo) ? -1 : c.Asked.Negated ? 0 : 1));
        // held to its limits: a number saved by an older version of the script may be outside them, and a word may be gone
        int Read(ScriptQuest q, ScriptRun? r) => Math.Clamp(r?.Get(name.Text) ?? q.State.GetFlag(name.Text), variable.Min, variable.Max);
        if (ReferenceEquals(variable.Words, YesNo)) return new Holds(Read, YesNo: true);
        if (variable.Words is not { } known) return new Holds(Read, Time: variable.Time);
        return new Holds((q, r) => Read(q, r) is var v && known.Values.Contains(v) ? v : 0, Words: known);
    }
}
