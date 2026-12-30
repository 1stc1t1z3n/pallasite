using System.Diagnostics;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Quest;
using Pallasite.API.Game.World;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Packets.Quest;
using Pallasite.Game.Persistence;
using Pallasite.Game.PlayerUtils;
using Pallasite.Game.World;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.Quest;

public abstract class Quest : IQuest
{
    public QuestState State { get; }
    public IPlayerEntity Player { get; }

    private string _questScript = "";
    private QuestSkin _currentSkin = QuestSkin.NORMAL;

    private TaskCompletionSource<bool>? _currentNextTask;
    private TaskCompletionSource<byte>? _currentChoiceTask;
    private int _waitId; // which wait owns CurrentQuest: a wait that ends late must not clear the talk that came after it

    /// <summary>The choice that waits for its answer now, if any</summary>
    internal TaskCompletionSource<byte>? PendingChoice => _currentChoiceTask is { Task.IsCompleted: false } c ? c : null;
    private TaskCompletionSource<string>? _currentInputTask;
    private int _currentChoiceCount;

    /// <summary>Above this the client means "continue" (the original: an answer above 250 resumes)</summary>
    private const byte MAX_CHOICE_ANSWER = 250;

    protected Quest(QuestState state, IPlayerEntity player)
    {
        State = state;
        Player = player;
    }

    // Written by Init (player load), read by GameEventManager on this player's packets; dies with the player.
    internal List<GameEventManager.NpcClickEvent> NpcClickEvents { get; } = [];
    internal List<GameEventManager.NpcGiveEvent> NpcGiveEvents { get; } = [];

    /// <summary>The quest drops of this quest (<see cref="RegisterDrop"/>); read when a monster of its player dies</summary>
    internal List<QuestDrop> Drops { get; } = [];

    /// <summary>
    /// QM-05: <paramref name="monster"/> (a proto id) drops <paramref name="item"/> with <paramref name="percent"/> % (0 to 100), for the player of
    /// this quest only, owned by him like any drop of his kill, while <paramref name="when"/> says the step is active (null: always) and he holds
    /// fewer than <paramref name="max"/> of the item. Nothing drops from a monster that was called or gives no loot (anybody could make it
    /// happen at will). The roll uses the server's random
    /// </summary>
    protected void RegisterDrop(uint monster, uint item, double percent, int max, Func<bool>? when = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(percent);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(percent, 100);
        ArgumentOutOfRangeException.ThrowIfLessThan(max, 1);
        Drops.Add(new QuestDrop(monster, item, percent, max, when));
    }

    /// <summary>What this quest does for the events of its player (<see cref="RegisterEvent"/>); read by the player's tick</summary>
    internal List<QuestEventHandler> Events { get; } = [];

    /// <summary>The places this quest waits for its player to come into (<see cref="RegisterArrival"/>)</summary>
    internal List<QuestArea> Areas { get; } = [];

    /// <summary>Bit per <see cref="QuestEventKind"/> this quest listens to</summary>
    internal int Listens { get; private set; }

    public abstract void Init();

    /// <summary>
    /// QM-08: runs <paramref name="work"/> once on the tick after <paramref name="delay"/>, for this quest's player. It stops when he leaves the game and does
    /// not survive a restart: what has to (a seal a day later) is a saved day or time. Dispose the result to cancel it
    /// </summary>
    protected IDisposable After(TimeSpan delay, Action work) =>
        Player is PlayerEntity p ? p.StartTimer(delay, work) : throw new InvalidOperationException("Timers need a player of the game");

    /// <summary>
    /// QM-08: the daily thing saved under <paramref name="flag"/> is open again: nothing is saved, or the day saved is before today (the day changes at
    /// <c>Game:Quests:DailyResetTime</c>, 06:00 in Lisbon). A clock put back does not open it twice
    /// </summary>
    protected bool OpenAgain(string flag) => Player is not PlayerEntity p || p.QuestDayIsOpen(State.GetFlag(flag));

    /// <summary>
    /// For this quest's player only: <paramref name="callback"/> runs when <paramref name="kind"/> happens to him and the
    /// <paramref name="condition"/> (if any) holds. The condition is a plain function of the event: it decides on
    /// the tick and allocates nothing; the callback may wait, and fails alone (logged, the others still run).
    /// The condition, and the part of the callback before its first await, run inside the kill, the purchase or the use: there it may set
    /// flags and send packets, it does not hit, kill or move anyone (the same rule as the core's level up). What needs more goes after an
    /// await, which resumes on the tick. A <see cref="QuestEventKind.Logout"/> callback does not wait at all: one that has not finished is logged as an error
    /// </summary>
    protected void RegisterEvent(QuestEventKind kind, Func<QuestEventArgs, Task> callback, Func<QuestEventArgs, bool>? condition = null)
    {
        ArgumentNullException.ThrowIfNull(callback);
        Events.Add(new QuestEventHandler(kind, callback, condition));
        Listens |= 1 << (int)kind;
    }

    /// <summary>
    /// QM-07: <paramref name="callback"/> runs when the validated movement of this quest's player comes into the circle of
    /// <paramref name="radius"/> units around (<paramref name="x"/>, <paramref name="y"/>) on <paramref name="map"/> (the map's name, the world's
    /// coordinates). It runs once for each entering: leaving the circle and coming back runs it again. Same rules as <see cref="RegisterEvent"/>.
    /// A step that starts and ends outside the circle does not count, whatever it crossed.
    /// <paramref name="when"/> is the step the quest waits for it in (<c>() =&gt; State.Name == "hunting"</c>): while it is false the place is not asked for at all and counts as not entered.
    /// "Arrived" means the first accepted step inside the circle, also after a push or a warp: it does not mean he walked there. Only this quest hears it, whatever number other quests use. With <paramref name="notByPush"/> a push into the circle does not count: only a step of his own that comes in from outside does
    /// </summary>
    protected void RegisterArrival(uint id, string map, int x, int y, int radius, Func<Task> callback, Func<bool>? when = null, bool notByPush = false)
    {
        ArgumentNullException.ThrowIfNull(map);
        ArgumentNullException.ThrowIfNull(callback);
        ArgumentOutOfRangeException.ThrowIfLessThan(radius, 1);
        Areas.Add(new QuestArea(id, map, x, y, radius, when) { NotByPush = notByPush });
        RegisterEvent(QuestEventKind.Arrive, _ => callback(), e => e.Id == id && (when is null || when()));
    }

    private const byte TargetPlace = 1;

    /// <summary>
    /// QM-07: puts this quest's arrow number <paramref name="slot"/> (1 to 15; the quest's own, two quests never share a number) at a place on the player's minimap and in the world (GC 125 then GC 123).
    /// Showing a number that is already shown sends its <c>TargetDelete</c> first: a second create with the same number would make a second entry in the client.
    /// The coordinates are the world's. Tick only. The name is cut at 32 characters
    /// </summary>
    protected void ShowArrow(int slot, string name, int x, int y)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(slot, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(slot, SlotsPerQuest - 1);
        ShowTarget(OwnNumber(slot), name, x, y);
    }

    /// <summary>The numbers of the targets the server builds: a quest's own arrows from 10000 (16 for each quest), the NPC arrows from 1000 (one for each quest)</summary>
    private const int SlotsPerQuest = 16, OwnBase = 10_000, NpcBase = 1_000;

    private int? _index;

    /// <summary>The quest's place in the player's list when it first needed a number, kept: the delete always names the number that was sent</summary>
    private int Index => _index ??= Player is PlayerEntity p ? p.Quests.Values.TakeWhile(q => !ReferenceEquals(q, this)).Count() : 0;

    private int OwnNumber(int slot) => OwnBase + Index * SlotsPerQuest + slot;

    private void ShowTarget(int id, string name, int x, int y, uint? vid = null)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (Player is not PlayerEntity { Connection: { } connection }) return;
        if (!_shown.Add(id)) connection.Send(new TargetDelete { Id = id });
        // a person in view is named by his vid, so that the arrow stands over him; a place is named by its point
        connection.Send(new TargetCreate { Id = id, Name = name.Length > 32 ? name[..32] : name, Type = vid is null ? TargetPlace : TargetCreate.Character, Vid = vid ?? 0 });
        connection.Send(new TargetUpdate { Id = id, X = x, Y = y });
    }

    /// <summary>QM-07: takes this quest's arrow number <paramref name="slot"/> away (GC 124)</summary>
    protected void HideArrow(int slot) => HideTarget(OwnNumber(slot));

    private void HideTarget(int id)
    {
        if (Player is PlayerEntity { Connection: { } connection } && _shown.Remove(id)) connection.Send(new TargetDelete { Id = id });
    }

    private readonly HashSet<int> _shown = [];

    private protected bool Shows(int slot) => _shown.Contains(OwnNumber(slot));

    /// <summary>At login and after a warp the client has forgotten every target: nothing counts as shown, so nothing is deleted and the arrow is sent again</summary>
    internal void ForgetArrows()
    {
        _shown.Clear();
        _arrowMode = 0;
        _arrowEntity = null;
        _arrowMap = null; // the NPC is looked for again
        _arrowStamp = (-1, -1, null);
        foreach (var area in Areas) area.Inside = false; // a warp: standing in a place on arriving counts as entering it
    }

    /// <summary>NPC click event for this quest's player only</summary>
    protected void RegisterNpcClickEvent(string name, uint npcId, Func<IPlayerEntity, uint, Task> callback,
        Func<IPlayerEntity, bool>? condition = null, Pallasite.API.Text? label = null, Func<bool?>? step = null)
    {
        label ??= Files?.Find(State.QuestId, "title"); // two quests on one person: each button carries its quest's title, not the person's name
        NpcClickEvents.Add(new GameEventManager.NpcClickEvent
        {
            Name = name, NpcId = npcId, Callback = callback, Condition = condition, Label = label, OfAQuest = true, Step = step
        });
    }

    /// <summary>NPC give event for this quest's player only; the count is how many of the stack were given</summary>
    protected void RegisterNpcGiveEvent(string name, uint npcId,
        Func<IPlayerEntity, ItemInstance, byte, Task> callback,
        Func<IPlayerEntity, ItemInstance, byte, bool>? condition = null) =>
        NpcGiveEvents.Add(new GameEventManager.NpcGiveEvent
        {
            Name = name, NpcId = npcId, Callback = callback, Condition = condition, OfAQuest = true
        });

    private const string EndOfDialogue = "[DONE]";

    /// <summary>The texts of the quest files (QM-10); set by the quest manager before <see cref="Init"/></summary>
    internal QuestTexts? Files { get; set; }

    /// <summary>
    /// A text of this quest's files (<c>quests/&lt;id&gt;.json</c>) in the player's language, for a page or a choice.
    /// A key the files do not have shows as <c>&lt;quest.key&gt;</c> and is logged
    /// </summary>
    protected string Say(string key, params object?[] args)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(args);
        return SayIn(Player.Language, key, args);
    }

    private protected string SayIn(Language language, string key, object?[] args, int? most = null) =>
        Files?.Say(State.QuestId, key, language, args, new QuestNames(this, Files.Names), most) ?? $"<{State.QuestId}.{key}>";

    /// <summary>
    /// The quest window's page (0xEE), to a client that asked for it (0xED): the lines <paramref name="keys"/> of this quest's texts with their marks, the steps
    /// as they stand, and the prizes of <paramref name="reward"/>, which must be the one that <see cref="CompleteAsync"/> pays. Nothing is sent to a client
    /// that did not ask (it gets the plain lines through <see cref="Line"/>). Call it before the lines of the page. <paramref name="reward"/> is the list that
    /// <see cref="CompleteAsync"/> is given (at most 6 prizes are shown; the reader keeps a file's reward within 6); <paramref name="fits"/> is the question the
    /// payment asks of each item (his class and path), so that the window and the payment agree; none: every prize is his. Tick only
    /// </summary>
    protected void ShowPage(QuestPageState state, int page, int pages, IReadOnlyList<string> keys, QuestReward? reward = null, int level = 0, string speaker = "", bool choose = false, Func<QuestRewardItem, bool>? fits = null, object?[]? args = null)
    {
        ArgumentNullException.ThrowIfNull(keys);
        ShowPage(state, page, pages, names => QuestWindow.BodyOf(Files!, State.QuestId, keys, Player.Language, names, args), reward, level, speaker, choose, fits);
    }

    /// <summary>The same with the lines of a script, which were wrapped already</summary>
    private protected void ShowPage(QuestPageState state, int page, int pages, IReadOnlyList<WrappedLine> lines, QuestReward? reward, int level) =>
        ShowPage(state, page, pages, names => QuestWindow.BodyOf(lines, names), reward, level, "", false, null);

    private void ShowPage(QuestPageState state, int page, int pages, Func<IMarkNames, byte[]> body, QuestReward? reward, int level, string speaker, bool choose, Func<QuestRewardItem, bool>? fits)
    {
        if (Player is not PlayerEntity { Connection: GameConnection { KnowsNewerPackets: true } connection, QuestStepsAsked: true } player || Files is not { } files) return;
        if ((state == QuestPageState.Running && !HasLetter) || files.Find(State.QuestId, "title") is null) return; // an offer and a paid reward have their page too
        var names = new QuestNames(this, files.Names);
        var steps = (Steps ?? []).Select(s => new QuestPageStep((byte)s.Kind, (ushort)Math.Clamp(s.Done, 0, ushort.MaxValue), (ushort)Math.Clamp(s.Total, 1, ushort.MaxValue), s.Arg is null ? Say(s.Key) : Say(s.Key, s.Arg), ""));
        var index = (ushort)(player.Quests.Values.TakeWhile(q => !ReferenceEquals(q, this)).Count() + 1);
        connection.Send(QuestWindow.Build(index, state, page, pages, State.QuestId, level, Title, speaker,
            body(names), steps, reward, choose, fits));
    }

    /// <summary>A text of a script in the lines it takes (<see cref="QuestTexts.Lines"/>)</summary>
    private protected List<WrappedLine> Wrapped(string key, object?[] args) =>
        Files?.Lines(State.QuestId, key, Player.Language, args, new QuestNames(this, Files.Names)) ?? [new([new MarkPiece(PieceKind.Text, $"<{State.QuestId}.{key}>")], false)];

    /// <summary>The line for the original client</summary>
    private protected string Plain(WrappedLine line) => QuestMarks.RenderPlain(line.Pieces, new QuestNames(this, Files?.Names), []);

    /// <summary>The names of a quest's marks: the game's for items and monsters, and a count by the step it names (<c>{count:wolves}</c> is the step <c>wolves.step</c>)</summary>
    private protected sealed class QuestNames(Quest owner, IMarkNames? inner) : IMarkNames
    {
        private QuestStep? StepOf(string arg) => owner.Steps?.Cast<QuestStep?>().FirstOrDefault(s => s!.Value.Key == arg + ".step");

        public string? NameOf(MarkKind kind, string arg) =>
            kind == MarkKind.Count ? StepOf(arg)?.Total.ToString(System.Globalization.CultureInfo.InvariantCulture) : inner?.NameOf(kind, arg);

        public uint IdOf(MarkKind kind, string arg) =>
            kind == MarkKind.Count ? (uint)(owner.Steps?.ToList().FindIndex(s => s.Key == arg + ".step") + 1 ?? 0) : inner?.IdOf(kind, arg) ?? 0;
    }

    /// <summary>A line of the page from the files: <see cref="Say(string, object?[])"/> and <see cref="Text(string)"/> together</summary>
    protected void Line(string key, params object?[] args) => Text(Say(key, args));

    /// <summary>Adds to a flag of the server (the value is read on the tick and saved by the write-behind queue) and returns the new value</summary>
    protected long AddServerFlag(string name, long delta = 1) => (Player as PlayerEntity)?.ServerFlags?.Add(name, delta) ?? 0;

    /// <summary>The quest <paramref name="questId"/> of this player is done (a quest of a class or of a file: the state is what tells)</summary>
    protected bool QuestDone(string questId) => QuestOf(questId)?.State.Name == "done";

    /// <summary>The quest of this player with this id, or null. It allocates nothing: the arrows ask</summary>
    private Quest? QuestOf(string questId)
    {
        foreach (var other in Player.Quests.Values) if (other is Quest quest && quest.State.QuestId == questId) return quest;
        return null;
    }

    /// <summary>
    /// The click on this quest's line in the quest page (CG 66): the page of what to do now, the text <c>letter.&lt;state&gt;</c> of the quest's file,
    /// or nothing when the file has none for the state. A quest overrides it for something else. Runs as an NPC click does: the player is not in
    /// another dialog.
    /// </summary>
    protected virtual Task LetterAsync()
    {
        var key = $"letter.{State.Name}";
        if (Files?.Find(State.QuestId, key) is null) return Task.CompletedTask;
        Line(key);
        Done();
        return Task.CompletedTask;
    }

    internal Task OpenLetterAsync() => HasLetter ? LetterAsync() : Task.CompletedTask;

    /// <summary>The answer to the client's request for the info of this quest's line (CG 66 with bit 31): the title and the counter, again</summary>
    internal void SendLetterInfo()
    {
        if (!_letterShown || Player is not PlayerEntity { Connection: { } connection } player) return;
        var index = (ushort)(player.Quests.Values.TakeWhile(q => !ReferenceEquals(q, this)).Count() + 1);
        var left = Left;
        var counter = left is null || Files?.Find(State.QuestId, "counter") is null ? null : Say("counter");
        connection.Send(new QuestInfo { Index = index, Title = Title, CounterName = counter, CounterValue = counter is null ? null : left });
    }

    private bool _letterShown;
    private int? _letterLeft;
    private int _letterNumber;

    /// <summary>The client has the line of this quest</summary>
    private protected bool LetterShown => _letterShown;

    /// <summary>What stands after the title, 0 for nothing. With another number it is another line for the client, so the old one is taken away first</summary>
    private protected virtual int TitleNumber => 0;

    private protected string Title => OwnTitle ?? (TitleNumber is > 0 and var number ? $"{Say("title")} {number}" : Say("title"));

    /// <summary>The title of a quest of the server's own, which has no file of texts; null: the text <c>title</c> of its file</summary>
    private protected virtual string? OwnTitle => null;

    /// <summary>Whether this quest has a line in the player's quest page: from its first step to its end (<c>done</c> or none)</summary>
    protected virtual bool HasLetter => State.Name is not ("" or "done");

    /// <summary>
    /// What is left of what the quest counts (monsters, items) for the counter of its line, or null for no counter. It is what is left,
    /// as the classic's hunts do: 10 of 10 becomes 9, 8, ... and 0 when it is done. It comes from the first of the <see cref="Steps"/> that
    /// asks for more than one. The counter's name is the text <c>counter</c> of the quest
    /// </summary>
    protected virtual int? Left
    {
        get
        {
            if (Steps is not { } steps) return null;
            foreach (var step in steps) if (step.Total > 1) return Math.Max(0, step.Total - step.Done);
            return null;
        }
    }

    /// <summary>
    /// QM-12: the things the quest asks for in the step the player is in, at most 6, for the quest panel of our client (<see cref="QuestSteps"/>): a monster
    /// count, an item count, a person to talk to, a duel, a place. What is done stays in the list until the step ends. Null or empty: none. The
    /// text of each is the quest's <c>&lt;key&gt;</c> (the key ends in <c>.step</c>, 32 characters at most). Built on each change: keep it small
    /// </summary>
    protected virtual IReadOnlyList<QuestStep>? Steps => null;

    private QuestStep[]? _stepsSent;

    /// <summary>The client's panel will be sent everything again (it asked, or the player came into a map)</summary>
    internal void ForgetSteps() => _stepsSent = null;

    /// <summary>
    /// Sends <see cref="QuestSteps"/> when what it holds has changed since the last time, to a client that asked for it. Called by the player's tick,
    /// so that several changes of one tick make one packet. A quest that ended sends nothing: its <see cref="QuestInfo"/> ended it
    /// </summary>
    internal void FlushSteps()
    {
        if (Player is not PlayerEntity { Connection: GameConnection { KnowsNewerPackets: true } connection, QuestStepsAsked: true } player || Files is null) return;
        var steps = HasLetter && Files.Find(State.QuestId, "title") is not null ? Steps ?? [] : null; // a step with nothing asked: the empty list, so the panel drops the old one
        if (steps is null)
        {
            _stepsSent = null;
            return;
        }

        var shown = steps.Take(QuestSteps.MaxSteps).ToArray();
        if (_stepsSent is not null && shown.SequenceEqual(_stepsSent)) return;
        if (_stepsSent is null && shown.Length == 0) return; // nothing was shown and nothing is asked
        _stepsSent = shown;
        steps = shown;
        var entries = new QuestStepEntry[shown.Length];
        for (var i = 0; i < shown.Length; i++)
        {
            var total = (ushort)Math.Clamp(steps[i].Total, 1, ushort.MaxValue);
            var text = steps[i].Arg is null ? Say(steps[i].Key) : Say(steps[i].Key, steps[i].Arg);
            entries[i] = new QuestStepEntry((byte)steps[i].Kind, (ushort)Math.Clamp(steps[i].Done, 0, total), total, text.Length > QuestTexts.StepMax ? text[..QuestTexts.StepMax] : text);
        }

        var index = (ushort)(player.Quests.Values.TakeWhile(q => !ReferenceEquals(q, this)).Count() + 1);
        connection.Send(new QuestSteps { Index = index, Steps = entries });
    }

    /// <summary>
    /// Brings the quest's line in the client's quest page up to date (GC 81): creates it when the quest begins (the title is the text
    /// <c>title</c>, in the player's language), updates the counter when it changes, and deletes it at the end. A quest without a <c>title</c>
    /// text has no line. Tick only.
    /// </summary>
    internal void SendLetter()
    {
        if (Player is PlayerEntity { QuestStepsAsked: true } asked) asked.QuestStepsDirty = true;
        SendLetterLine();
        SendArrow();
    }

    /// <summary>
    /// QM-07: the number of the NPC this quest's player should go to in the step he is in, or null for none. The arrow follows it
    /// (<see cref="SendArrow"/>); an NPC that is not on the player's map has no arrow
    /// </summary>
    protected virtual uint? ArrowNpc => null;

    private uint? _arrowWanted;
    private IMap? _arrowMap;
    private MonsterEntity? _arrowEntity;
    private byte _arrowMode; // what the client has: 0 nothing, 1 the place, 2 the person (his vid)
    private (long Changes, int Level, IMap? Map) _arrowStamp = (-1, -1, null); // what ArrowNpc was last worked out for
    private Quest?[]? _arrowReads; // a login makes the quests of a player anew, and this with them

    /// <summary>
    /// The other quests that <see cref="ArrowNpc"/> asks about: with them it is worked out again only when this quest or one of those changed. Null, when the
    /// quest does not say: any change of any quest of his is a reason
    /// </summary>
    private protected virtual IReadOnlyList<string>? ArrowReads => null;

    /// <summary>What the hour changes of <see cref="ArrowNpc"/>, for a quest that has <see cref="ArrowReads"/>: another number is a reason to work it out again</summary>
    private protected virtual byte ArrowClock => 0;

    /// <summary>Another one after every change that may move the arrow. The states only count up, so the sum is another one after each</summary>
    private long ArrowChanges(PlayerEntity player)
    {
        if (ArrowReads is not { } ids) return player.QuestChanges;
        _arrowReads ??= new Quest?[ids.Count];
        long sum = State.Changes;
        for (var i = 0; i < _arrowReads.Length; i++) sum += (_arrowReads[i] ??= QuestOf(ids[i]))?.State.Changes ?? 0;
        return (sum << 8 | ArrowClock) << 2 | (byte)((byte)player.Player.SkillGroup & 3); // the path is no state of a quest, and both the start and a step ask for it
    }

    /// <summary>How far inside the view the person must come before the arrow changes over from the place to him: a player at the edge does not flip it every second</summary>
    private const int ViewSlack = 500;

    /// <summary>
    /// The arrow of this quest (its target number is the quest's place in the player's list) on the NPC of <see cref="ArrowNpc"/>: put, moved or taken away.
    /// The person is named by his vid while he is in the player's view (the client draws the arrow over him and follows him), and by his place while he is not
    /// (the minimap and the big map keep the point); the two change over as he comes into view or goes. Tick only. <see cref="ArrowNpc"/> is worked out
    /// again only when the quest, one it asks about (<see cref="ArrowReads"/>), his level, path or map changed; the person is one lookup in the map's index; the once-a-second
    /// pass (<see cref="TickArrow"/>) is then a compare and one distance, and sends the arrow once the player is on a map
    /// ponytail: what a quest reads from outside those (the bag) is seen at the next change of those
    /// </summary>
    private void SendArrow()
    {
        if (Player is not PlayerEntity { Connection: { } connection, Map: { } map } player) return;
        var stamp = (ArrowChanges(player), (int)player.Player.Level, map);
        var target = NpcBase + Index;
        if (stamp != _arrowStamp || _arrowEntity is { } gone && !ReferenceEquals(gone.Map, map))
        {
            _arrowStamp = stamp;
            SendPlaceArrows(map);
            var wanted = ArrowNpc;
            if (wanted != _arrowWanted || !ReferenceEquals(map, _arrowMap) || _arrowEntity is not null && !ReferenceEquals(_arrowEntity.Map, map))
            {
                _arrowWanted = wanted;
                _arrowMap = map;
                HideTarget(target);
                _arrowMode = 0;
                _arrowEntity = null;
            }
        }

        // the person may have come after the first look (the map was loading): one lookup, until he is found
        if (_arrowEntity is null && _arrowWanted is { } id && map is Pallasite.Game.World.Map known) _arrowEntity = known.PersonOf(id);
        if (_arrowEntity is not { } e) return;
        var dx = (double)player.PositionX - e.PositionX;
        var dy = (double)player.PositionY - e.PositionY;
        var limit = Entity.VIEW_DISTANCE - (_arrowMode == TargetCreate.Character ? 0 : ViewSlack);
        var inView = dx * dx + dy * dy <= (double)limit * limit;
        var mode = inView ? TargetCreate.Character : TargetPlace;
        if (mode == _arrowMode) return;
        _arrowMode = mode;
        ShowTarget(target, e.Proto.TranslatedName, e.PositionX, e.PositionY, inView ? e.Vid : null);
    }

    /// <summary>The arrows of the quest's places (<see cref="ShowArrow"/>), looked at whenever the one on the person is</summary>
    private protected virtual void SendPlaceArrows(IMap map)
    {
    }

    /// <summary>Runs once a second from the player's tick: the arrow reaches a player who was not on a map when it was first asked for, and changes over with the view</summary>
    internal void TickArrow()
    {
        SecondPassed();
        if (CountsWhatIsCarried || PanelMoved()) SendLetter(); // the counter follows the bag: nothing tells the quest that an item came or went
        else SendArrow();
    }

    /// <summary>Once a second while he plays: what ends by the clock</summary>
    private protected virtual void SecondPassed()
    {
    }

    /// <summary>A line of the panel that follows the clock says something else than the last time this was asked</summary>
    private protected virtual bool PanelMoved() => false;

    /// <summary>The step he is in counts what he carries (a hand-over), so its line is looked at again every second: a pickup changes it with no event of the quest</summary>
    protected virtual bool CountsWhatIsCarried => false;

    private void SendLetterLine()
    {
        if (Player is not PlayerEntity { Connection: { } connection } player) return;
        var show = HasLetter && (OwnTitle is not null || Files?.Find(State.QuestId, "title") is not null);
        var index = (ushort)(player.Quests.Values.TakeWhile(q => !ReferenceEquals(q, this)).Count() + 1);
        var left = show ? Left : null;
        if (!show)
        {
            if (!_letterShown) return;
            _letterShown = false;
            connection.Send(new QuestInfo { Index = index, Begin = false });
            return;
        }

        if (_letterShown && _letterNumber != TitleNumber)
        {
            _letterShown = false;
            connection.Send(new QuestInfo { Index = index, Begin = false });
        }

        var counter = left is null || Files?.Find(State.QuestId, "counter") is null ? null : Say("counter");
        if (_letterShown && (left is null || left == _letterLeft)) return; // nothing the page shows has changed
        connection.Send(new QuestInfo
        {
            Index = index,
            Begin = _letterShown ? null : true,
            Title = _letterShown ? null : Title,
            CounterName = counter,
            CounterValue = counter is null ? null : left,
        });
        _letterShown = true;
        _letterLeft = left;
        _letterNumber = TitleNumber;
    }

    protected void SendScript()
    {
        // a page that only ends the dialogue (a silent Done) has nothing to show: the client would open an empty window with an
        // OK that hides the interface, so it goes with the skin for no window (the original's rule: 0 closes without a window)
        var skin = _questScript.Replace("[ENTER]", "", StringComparison.Ordinal) == EndOfDialogue ? QuestSkin.NO_WINDOW : _currentSkin; // [ENTER][DONE] shows nothing either
        Player.Connection.Send(new QuestScript { Skin = (byte)skin, Source = _questScript });

        _currentSkin = QuestSkin.NORMAL;
        _questScript = "";
    }

    protected void SetSkin(QuestSkin skin)
    {
        _currentSkin = skin;
    }

    public bool Answer(byte answer)
    {
        if (answer > MAX_CHOICE_ANSWER)
        {
            return _currentNextTask?.TrySetResult(true) ?? false;
        }

        // The answer comes from the client: an option that was not offered (or a second answer) is ignored
        if (_currentChoiceTask is { Task.IsCompleted: false } && answer < _currentChoiceCount)
        {
            return _currentChoiceTask.TrySetResult(answer);
        }

        // a page with no options (a [NEXT] or a text box) that gets an option's answer: the client closed its window (Esc sends the refusal of the
        // offer, "not now") and nothing is left to answer. The talk ends as a refusal does; keeping it open would keep the player from every person
        if (_currentNextTask is { Task.IsCompleted: false } || _currentInputTask is { Task.IsCompleted: false } ||
            _currentPickTask is { Task.IsCompleted: false })
        {
            Cancel();
            return true;
        }

        return false;
    }

    /// <summary>
    /// The text the player typed (CG 30, QuestInputString), answering <see cref="InputAsync"/>. Returns false,
    /// and changes nothing, if no input waits for it.
    /// </summary>
    public bool Input(string text) => _currentInputTask?.TrySetResult(text) ?? false;

    /// <summary>
    /// The bag place the player picked (CG 114, ScriptSelectItem), answering <see cref="SelectItemAsync"/>. Returns false, and changes
    /// nothing, if no pick waits for it.
    /// </summary>
    public bool Pick(uint place) => _currentPickTask?.TrySetResult(place) ?? false;

    private TaskCompletionSource<uint>? _currentPickTask;

    /// <summary>
    /// Sends the page that asks the player to pick an item of his bag and waits for its place. The place comes from the client: the
    /// caller reads what is there again. A place of 0 cannot be told from no pick: take it as none.
    /// </summary>
    protected async Task<uint> SelectItemAsync()
    {
        _currentPickTask?.TrySetCanceled();
        _currentPickTask = new TaskCompletionSource<uint>();

        _questScript += "[SELECT_ITEM]";

#pragma warning disable VSTHRD003 // avoid awaiting foreign tasks - is ok here
        return await WaitAsync(_currentPickTask.Task, SendScript);
#pragma warning restore VSTHRD003
    }

    /// <summary>The dialog waits at an option to choose, a text to type or an item to pick (a [NEXT] is no question)</summary>
    internal bool WaitsAtQuestion => _currentChoiceTask is { Task.IsCompleted: false } || _currentInputTask is { Task.IsCompleted: false } ||
                                     _currentPickTask is { Task.IsCompleted: false };

    public void Cancel()
    {
        // first what the end clears: the script goes on inline when its wait is cancelled, and may start another dialog, whose wait this must not clear
        _questScript = ""; // what was written for a page that never left does not go into the next dialog
        EndWait();
        // the three waits are taken first: a script that goes on inline may open a wait of another kind, and that one stays
        var (next, choice, input, pick) = (_currentNextTask, _currentChoiceTask, _currentInputTask, _currentPickTask);
        next?.TrySetCanceled();
        choice?.TrySetCanceled();
        input?.TrySetCanceled();
        pick?.TrySetCanceled();
    }

    /// <summary>
    /// The player waits for one dialog at a time (GameEventManager ignores NPC clicks and gives meanwhile, like
    /// the original's quest IsRunning): set while a page waits for the answer, cleared when the wait ends.
    /// </summary>
    private async Task<T> WaitAsync<T>(Task<T> answer, Action send)
    {
        // the dialog is ready for its answer before the page leaves: an answer that comes back at once (inside the send, or on another thread before
        // the line after it) finds the dialog waiting, and one that cannot be sent leaves nothing waiting
        Player.CurrentQuest = this;
        var mine = ++_waitId;
        try
        {
            send();
#pragma warning disable VSTHRD003 // avoid awaiting foreign tasks - is ok here
            return await answer;
#pragma warning restore VSTHRD003
        }
        finally
        {
            if (mine == _waitId) EndWait();
        }
    }

    private void EndWait()
    {
        if (ReferenceEquals(Player.CurrentQuest, this))
        {
            Player.CurrentQuest = null;
        }
    }

    protected void Text(string str)
    {
        _questScript += str + "[ENTER]";
    }

    /// <summary>A line of the page in the player's language</summary>
    protected void Text(Pallasite.API.Text text) => Text(Say(text));

    protected void Text<T0, T1>(Pallasite.API.Text text, T0 arg0, T1 arg1)
    {
        ArgumentNullException.ThrowIfNull(text);
        Text(text.Format(Player.Language, QuestTexts.Arg(arg0, Player.Language), QuestTexts.Arg(arg1, Player.Language)));
    }

    /// <summary>A text in the player's language, for a page or a choice</summary>
    protected string Say(Pallasite.API.Text text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return text.Format(Player.Language);
    }

    protected string Say<T0>(Pallasite.API.Text text, T0 arg0)
    {
        ArgumentNullException.ThrowIfNull(text);
        return text.Format(Player.Language, QuestTexts.Arg(arg0, Player.Language));
    }

    /// <summary>
    /// Sends the page with a [NEXT] button and waits for the player to press it (or close the window, also 254),
    /// like the original's wait(). The rest of the dialog runs when the answer arrives (QuestAnswerHandler).
    /// </summary>
    protected async Task NextAsync()
    {
        _currentNextTask?.TrySetCanceled();
        _currentNextTask = new TaskCompletionSource<bool>();

        _questScript += "[NEXT]";

#pragma warning disable VSTHRD003 // avoid awaiting foreign tasks - is ok here
        await WaitAsync(_currentNextTask.Task, SendScript);
#pragma warning restore VSTHRD003
    }

    /// <summary>
    /// Sends the page with a text box and waits for what the player types, like the original's input(): the
    /// client sends it back in QuestInputString (at most 64 characters; empty if the box is left empty)
    /// </summary>
    protected async Task<string> InputAsync()
    {
        _currentInputTask?.TrySetCanceled();
        _currentInputTask = new TaskCompletionSource<string>();

        _questScript += "[INPUT]";

#pragma warning disable VSTHRD003 // avoid awaiting foreign tasks - is ok here
        return await WaitAsync(_currentInputTask.Task, SendScript);
#pragma warning restore VSTHRD003
    }

    protected async Task<byte> ChoiceAsync(bool done = false, params string[] options)
    {
        ArgumentNullException.ThrowIfNull(options);
        Debug.Assert(options.Length > 0);

        // not an assertion, and before anything is written: in Release too, an option with a mark would split the script into another option
        foreach (var option in options)
        {
            if (option.AsSpan().IndexOfAny(";|]") >= 0)
                throw new ArgumentException("An option of a choice has ; | or ], the marks of the script", nameof(options));
        }

        _currentChoiceTask?.TrySetCanceled();
        _currentChoiceTask = new TaskCompletionSource<byte>();
        _currentChoiceCount = options.Length;

        _questScript += "[QUESTION ";

        for (var i = 0; i < options.Length; i++)
        {
            if (i != 0)
            {
                _questScript += "|";
            }

            _questScript += $"{i + 1};" + options[i];
        }

        _questScript += "]";

        if (done)
        {
            _questScript += "[DONE]";
        }


#pragma warning disable VSTHRD003 // avoid awaiting foreign tasks - is ok here
        return await WaitAsync(_currentChoiceTask.Task, SendScript);
#pragma warning restore VSTHRD003
    }

    /// <summary>
    /// Moves the quest from the state <paramref name="from"/> to <paramref name="to"/> and gives the reward, all or
    /// nothing. Everything is decided and changed in one step with no await (the way a trade is completed): the player
    /// can receive, the quest is in <paramref name="from"/>, the yang fits, and every item fits the bag. Only then the
    /// state moves, the items go in, the yang and experience are added and one write unit with all of it is queued;
    /// if anything does not serve, nothing was touched and there is nothing to undo. Two answers to the same dialog
    /// get one <see cref="QuestRewardResult.Granted"/>, and while a reward waits for the database the player gets no
    /// other (<see cref="QuestRewardResult.Busy"/>, so a step chained from this one waits its turn).
    /// Then it waits for the commit with the new items held (not movable, usable or droppable); the client sees the
    /// items and the points only after it. If the database refuses, the usual dead letter ends the session, the client
    /// saw nothing, and this throws <see cref="DeadLetterException"/>.
    /// <paramref name="alongside"/> runs in the same unit, right after the state moves (the flags that must be saved with it or not at all).
    /// <paramref name="flags"/> are set in the same change of the state as the step, so a limit they pass leaves the state as it was.
    /// An open trade does not stop it: the trade checks the bag again when it is accepted.
    /// </summary>
    // ponytail: the experience goes through AddPoint, which may show a level up to the client before the commit; the
    // session ends if the database refuses, so the next login has the old level.
    protected Task<QuestRewardResult> CompleteAsync(string from, string to, QuestReward? reward = null, Action? alongside = null, (string Flag, int Value)[]? flags = null) =>
        ExchangeAsync(from, to, reward, alongside, flags, null, 0);

    /// <summary><see cref="CompleteAsync"/> that also takes: the stacks and the yang go in the same unit as the step and the reward, or nothing does.
    /// <paramref name="horse"/>, above 0, is the level his horse has with it</summary>
    private protected async Task<QuestRewardResult> ExchangeAsync(string from, string to, QuestReward? reward, Action? alongside, (string Flag, int Value)[]? flags,
        IReadOnlyList<(ItemInstance Item, byte Count)>? takes, uint cost, byte horse = 0)
    {
        ArgumentNullException.ThrowIfNull(from);
        ArgumentNullException.ThrowIfNull(to);
        reward ??= new QuestReward();
        if (Player is not PlayerEntity player || !player.CanReceiveReward)
        {
            return QuestRewardResult.Unavailable;
        }

        if (State.Name != from)
        {
            return QuestRewardResult.WrongState;
        }

        if (player.RewardPending)
        {
            return QuestRewardResult.Busy;
        }

        if (flags is not null && !State.Fits(flags)) return QuestRewardResult.Unavailable; // asked before anything is given: inside the grant it would be too late

        if (reward.Gold > 0 && YangLimit.Refuses(player.Player.Gold, (long)player.Player.Gold - cost + reward.Gold))
        {
            return QuestRewardResult.TooMuchGold;
        }

        var items = new List<ItemInstance>();
        foreach (var spec in reward.Items ?? [])
        {
            var proto = player.ItemManager.GetItem(spec.Vnum) ??
                        throw new ArgumentException($"The reward has an item that does not exist: {spec.Vnum}");
            var item = player.ItemManager.CreateItem(proto, spec.Count);
            (player as PlayerEntity)?.Creation?.Draw(proto, item);
            items.Add(item);
        }

        // One grant (PlayerEntity.GrantAsync): the items staged in memory first (the biggest first, the stacks of their kind first), then one
        // unit with the state step, the items, the yang and the experience. Once the commit was asked for, a refusal (dead letter, stopped
        // queue, superseded session) ends the session at once, before the throw reaches here (PlayerEntity.OnDeadLettered closes the
        // connection and nothing of the player is written again), and what is in memory is put back: the bag, the
        // yang and the experience by the grant, the state and the horse by the Undo below.
        var before = (State.Name, Flags: State.Flags.ToArray());
        var data = player.Player;
        var stable = (data.HorseLevel, data.HorseHealth, data.HorseStamina, data.HorseOutSince, data.HorseStaminaAt, data.HorseOutMs);
        using var move = MoveScope.Begin(MoveReason.Quest);
        var granted = await player.GrantAsync(new PlayerEntity.Grant(items, reward.Gold, reward.Experience, InUnit: () =>
        {
            if (flags is null) State.SetName(to);
            else State.TryTransition(from, to, flags);
            alongside?.Invoke(); // the flags of the step: in the same unit as the state
            if (horse > 0) player.SetHorseData(horse); // he gets off, with its packets, after the write
        }, Undo: () =>
        {
            if (horse > 0) (data.HorseLevel, data.HorseHealth, data.HorseStamina, data.HorseOutSince, data.HorseStaminaAt, data.HorseOutMs) = stable;
            State.TryTransition(State.Name, before.Name, [.. State.Flags.Keys.Select(k => (k, 0)).Where(f => !before.Flags.Any(b => b.Key == f.k)), .. before.Flags.Select(b => (b.Key, b.Value))]);
        }, Takes: takes, Cost: cost)); // State: queued by its own hook, it joins the unit
        if (horse > 0 && granted.Done) player.GiveHorse(horse);
        return granted.Outcome switch
        {
            PlayerEntity.GrantOutcome.NoSpace => QuestRewardResult.NoSpace,
            PlayerEntity.GrantOutcome.TooMuchYang => QuestRewardResult.TooMuchGold,
            PlayerEntity.GrantOutcome.Unavailable => QuestRewardResult.Unavailable,
            _ => QuestRewardResult.Granted
        };
    }

    /// <summary>The experience of a reward for this player: the amount, the part of what he misses, or the part of what a level needs</summary>
    /// <param name="draw">Between its two numbers, where it has two; else it is the least</param>
    private protected uint ExperienceOf(Files.RewardDef reward, bool draw = false, bool comesAgain = false)
    {
        var amount = Drawn(reward.ExperienceFrom, reward.PercentOfMissing > 0 ? (uint)reward.PercentOfMissing : reward.PercentOfLevel > 0 ? (uint)reward.PercentOfLevel : reward.Experience, draw);
        return Player is not PlayerEntity p ? reward.Experience
            : reward.PercentOfMissing > 0 ? p.ExperiencePart((int)amount, comesAgain)
            : reward.PercentOfLevel > 0 ? p.ExperiencePartOf(reward.OfLevel, (int)amount, comesAgain) : amount;
    }

    /// <param name="least">0 when nothing is drawn</param>
    private protected uint Drawn(uint least, uint most, bool draw) => least == 0 ? most : draw && Player is PlayerEntity p ? (uint)p.RollInclusive((int)least, (int)most) : least;

    private int _taking; // taken by a hand-over that has not left the bag yet: the panel does not count it twice

    /// <summary>How many of the item the player carries, without what a hand-over is taking now</summary>
    private protected int Carried(uint item) => Math.Max(0, Player.Inventory.Items.CountOf(item) - _taking);

    /// <summary>
    /// Takes <paramref name="take"/> of a stack the player handed over and counts them in <paramref name="flag"/>, in one unit (the way a reward is paid): a stop
    /// between them cannot leave the credit without the item, or the item without the credit. False: he could not give now, and nothing changed
    /// </summary>
    private protected async Task<bool> TakeInAsync(string flag, ItemInstance item, int take)
    {
        _taking += take; // counted by the step and still in the bag until the unit is done: the letter counts them once
        var before = State.GetFlag(flag);
        var taken = false;
        using var move = MoveScope.Begin(MoveReason.Quest);
        try
        {
            taken = Player is PlayerEntity p && (await p.GrantAsync(new PlayerEntity.Grant([], Spend: item, SpendCount: (byte)take, InUnit: () => State.AddFlag(flag, take),
                Undo: () => State.SetFlag(flag, before)))).Done; // not a catch here: a failure after the commit (the cache) must keep the credit, the item is gone
        }
        finally
        {
            _taking -= take;
        }

        if (taken) SendLetter(); // the item left the bag after the counter went up: what the line shows is the new count, not both
        return taken;
    }

    protected void Done(bool silent = false)
    {
        if (!silent)
        {
            _questScript += "[ENTER]";
        }

        _questScript += "[DONE]";

        SendScript();
    }
}