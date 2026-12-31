using Microsoft.Extensions.Logging;
using Pallasite.API;
using Pallasite.API.Features;
using Pallasite.API.Game.Types.Players;

namespace Pallasite.Features.Arena;

/// <summary>Who is in the game, for the queue: the account, the class and the level, and the party of a player</summary>
internal readonly record struct ArenaPerson(uint Id, Guid Account, string Name, EPlayerClass Class, byte Level, uint PartyLeader, IReadOnlyList<uint> Party);

/// <summary>How an opponent is told: only class and level, the name appears when the match begins. A formatted argument of a text, in the language of who reads it</summary>
internal sealed record ArenaWho(IReadOnlyList<(EPlayerClass Class, byte Level)> Fighters)
{
    public string Describe(Language language)
    {
        var parts = new string[Fighters.Count];
        for (var i = 0; i < parts.Length; i++)
        {
            var (c, level) = Fighters[i];
            var name = c switch { EPlayerClass.WARRIOR => ArenaTexts.Warrior, EPlayerClass.NINJA => ArenaTexts.Ninja, EPlayerClass.SURA => ArenaTexts.Sura, EPlayerClass.SHAMAN => ArenaTexts.Shaman, EPlayerClass.LYCAN => ArenaTexts.Lycan, _ => throw new InvalidOperationException($"a class without a name: {c}") };
            parts[i] = ArenaTexts.Fighter.Format(language, name.Format(language), level);
        }

        return string.Join(" + ", parts);
    }
}

/// <summary>What the queue asks of the world. A fake one in the tests; the real one (<see cref="Arena"/>) is the core's world and parties</summary>
internal interface IArenaPeople
{
    ArenaPerson? Find(uint id);

    /// <summary>The check of the core (<see cref="IArenaMatches.WhyNot"/>): null if he may be put in a match now</summary>
    Text? WhyNot(uint id);

    void Tell(uint id, Text text, params object[] args);

    /// <summary>A match was made: what the queue knows of it, to count its result</summary>
    void MatchStarted(int number, ArenaMatchInfo info)
    {
    }
}

internal readonly record struct ArenaRefusal(Text Text, object? Arg = null);

/// <summary>
/// The queue (docs/design/combat/arenas.md, sections 2 and 4), on the tick. One queue, two sizes that never mix. The oldest waiting is looked at first
/// and gets the closest one in points; the distance accepted grows with the wait, and after a while the other ranking is accepted too (a match
/// that moves no points). A match is called, each player answers, and it starts in one step of the core. <b>Lengths of time are on the
/// monotonic clock</b> (<see cref="TimeProvider.GetTimestamp"/>): a wall clock that jumps changes no wait, no call and no refusal. The wall clock
/// is read only for the hour of the day (<see cref="ArenaSchedule"/>).
/// </summary>
internal sealed class ArenaQueue(ArenaOptions options, ArenaSchedule schedule, IArenaPeople people, IArenaMatches matches, TimeProvider time,
    ILogger? logger = null)
{
    /// <summary>The most players that wait: one more is refused</summary>
    internal const int Capacity = 200;

    private sealed class Entry(uint[] ids, Guid[] accounts, uint[] parties, int size, int points, int range, TimeSpan since)
    {
        public uint[] Ids { get; } = ids;
        public Guid[] Accounts { get; } = accounts;
        public uint[] Parties { get; } = parties; // the leader of the party of each one, 0: none
        public int Size { get; } = size;
        public int Points { get; } = points;
        public int Range { get; } = range;
        public TimeSpan Since { get; } = since;
        public bool Called;
        public TimeSpan? BusySince;
        public TimeSpan RetryAt;
    }

    private sealed class Call(Entry a, Entry b, TimeSpan expires, bool noPoints)
    {
        public Entry A { get; } = a;
        public Entry B { get; } = b;
        public TimeSpan Expires { get; } = expires;
        public bool NoPoints { get; } = noPoints;
        public HashSet<uint> Yes { get; } = [];
    }

    private static readonly TimeSpan RecentPairs = TimeSpan.FromMinutes(10), CannotStartRetry = TimeSpan.FromSeconds(10);
    private readonly long _origin = time.GetTimestamp();
    private readonly List<Entry> _queue = [];
    private readonly List<Call> _calls = [];
    private readonly Dictionary<Guid, (TimeSpan Until, Text Why)> _refusedUntil = []; // by account, and the text that says why
    private readonly Dictionary<(Guid, Guid), TimeSpan> _recent = []; // by pair of accounts: another character of the same two accounts is the same pair
    private bool _halted;

    /// <summary>Where the matches are, from the options; null when no map is given</summary>
    private ArenaSite? Site => options.Map.Length == 0 ? null : _site ??= new ArenaSite(options.Map,
        [.. options.Points.TeamA.Select(p => (p.X, p.Y))], [.. options.Points.TeamB.Select(p => (p.X, p.Y))]);

    private ArenaSite? _site;

    /// <summary>The monotonic clock of the queue</summary>
    internal TimeSpan Now => time.GetElapsedTime(_origin);

    public int Waiting => _queue.Count;

    /// <summary>One player of the queue, for the notices: seconds waited, and while called the seconds left to answer and the opponents</summary>
    internal readonly record struct ArenaSlot(uint Id, int Size, bool Called, int Waited, int Left, uint[] Opponents);

    /// <summary>Every player who is in the queue or in a call now, added to <paramref name="into"/></summary>
    internal void Slots(List<ArenaSlot> into)
    {
        var now = Now;
        foreach (var entry in _queue)
        {
            var call = entry.Called ? CallOf(entry.Ids[0]) : null;
            var others = call is null ? [] : ReferenceEquals(call.A, entry) ? call.B.Ids : call.A.Ids;
            var left = call is null ? 0 : (int)Math.Ceiling((call.Expires - now).TotalSeconds);
            foreach (var id in entry.Ids) into.Add(new ArenaSlot(id, entry.Size, call is not null, (int)(now - entry.Since).TotalSeconds, Math.Max(0, left), others));
        }
    }
    public int Calls => _calls.Count;

    private static bool Has(Entry e, uint id)
    {
        foreach (var x in e.Ids)
        {
            if (x == id) return true;
        }

        return false;
    }

    private Entry? EntryOf(uint id)
    {
        foreach (var e in _queue)
        {
            if (Has(e, id)) return e;
        }

        return null;
    }

    /// <summary>Why a player cannot enter now, or null. Nothing changes</summary>
    public ArenaRefusal? Check(uint id, int size)
    {
        var now = Now;
        if (_halted) return new ArenaRefusal(ArenaTexts.Halted);
        var wall = time.GetUtcNow();
        if (!schedule.IsOpen(wall))
            return new ArenaRefusal(ArenaTexts.Closed, schedule.NextOpening(wall) is { } next ? schedule.Local(next, wall) : "-");
        if (people.Find(id) is not { } me) return new ArenaRefusal(Text.None);
        if (size is not (1 or 2)) return new ArenaRefusal(ArenaTexts.Usage);
        if (EntryOf(id) is not null) return new ArenaRefusal(ArenaTexts.AlreadyIn);
        if (_queue.Count + size > Capacity) return new ArenaRefusal(ArenaTexts.Full);
        if (size == 2 && (me.Party.Count != 2 || me.PartyLeader != id)) return new ArenaRefusal(ArenaTexts.NeedPair);
        foreach (var member in size == 2 ? me.Party : [id])
        {
            if (people.Find(member) is not { } p) return new ArenaRefusal(ArenaTexts.NeedPair);
            if (_refusedUntil.TryGetValue(p.Account, out var wait) && wait.Until > now) // the wait is the account's, not the character's
                return new ArenaRefusal(wait.Why, (int)Math.Ceiling((wait.Until - now).TotalMinutes));
            if (p.Level < options.MinLevel) return new ArenaRefusal(ArenaTexts.TooLow, options.MinLevel);
            if (EntryOf(member) is not null) return new ArenaRefusal(ArenaTexts.AlreadyIn);
            if (people.WhyNot(member) is { } why) return new ArenaRefusal(why);
        }

        return null;
    }

    /// <summary>Puts the player (and his partner) in the queue with the points of the ranking he is in, or says why not</summary>
    public ArenaRefusal? Enter(uint id, int size, int points)
    {
        if (Check(id, size) is { } refusal) return refusal;
        var me = people.Find(id)!.Value;
        var ids = size == 2 ? [.. me.Party] : new[] { id };
        var people2 = new ArenaPerson[ids.Length];
        byte level = 0;
        for (var i = 0; i < ids.Length; i++)
        {
            people2[i] = people.Find(ids[i])!.Value;
            level = Math.Max(level, people2[i].Level);
        }

        var accounts = new Guid[ids.Length];
        var parties = new uint[ids.Length];
        for (var i = 0; i < ids.Length; i++) (accounts[i], parties[i]) = (people2[i].Account, people2[i].PartyLeader);
        _queue.Add(new Entry(ids, accounts, parties, size, points, level >= options.UpperFrom ? 1 : 0, Now));
        foreach (var m in ids) people.Tell(m, ArenaTexts.Entered, size);
        return null;
    }

    /// <summary>
    /// <c>/arena leave</c>: out of the queue; with a call open it counts as a "no" (and the call goes with the entry). False: he was not in the queue
    /// </summary>
    public bool Leave(uint id)
    {
        var entry = EntryOf(id);
        if (entry is null) return false;
        if (CallOf(id) is { } call) Refuse(call, [id], punish: true);
        else _queue.Remove(entry);
        return true;
    }

    private Call? CallOf(uint id)
    {
        foreach (var call in _calls)
        {
            if (Has(call.A, id) || Has(call.B, id)) return call;
        }

        return null;
    }

    /// <summary>One player says yes or no to the call he is in. False: there is none</summary>
    public bool Answer(uint id, bool yes)
    {
        if (CallOf(id) is not { } call) return false;
        if (!yes)
        {
            Refuse(call, [id], punish: true);
            return true;
        }

        call.Yes.Add(id);
        people.Tell(id, ArenaTexts.Answered);
        if (call.Yes.Count == call.A.Ids.Length + call.B.Ids.Length) Start(call);
        return true;
    }

    /// <summary>A player left the game (logout, lost connection, the character screen): with a call open it counts as a "no"</summary>
    public void Gone(uint id) => Leave(id);

    /// <summary>Once a second</summary>
    public void Tick()
    {
        var now = Now;
        var open = schedule.IsOpen(time.GetUtcNow());
        for (var i = _queue.Count - 1; i >= 0; i--)
        {
            var entry = _queue[i];
            if (!open && !entry.Called)
            {
                _queue.RemoveAt(i);
                Tell(entry, ArenaTexts.ClosedNow);
            }
            else if (Offline(entry)) // somebody is not in the game
            {
                if (entry.Called) continue; // the call decides
                _queue.RemoveAt(i);
            }
            else Busy(entry, now);
        }

        for (var i = _calls.Count - 1; i >= 0; i--)
        {
            var call = _calls[i];
            if (call.Expires > now) continue;
            Refuse(call, Silent(call), punish: true);
        }

        Prune(now);
        if (open && !_halted) Pair(now);
    }

    private bool Offline(Entry e)
    {
        foreach (var id in e.Ids)
        {
            if (people.Find(id) is null) return true;
        }

        return false;
    }

    private static uint[] Silent(Call call)
    {
        var list = new List<uint>(4);
        foreach (var e in new[] { call.A, call.B })
        {
            foreach (var id in e.Ids)
            {
                if (!call.Yes.Contains(id)) list.Add(id);
            }
        }

        return [.. list];
    }

    private readonly List<Guid> _scratchAccounts = [];
    private readonly List<(Guid, Guid)> _scratchPairs = [];

    private static (Guid, Guid) PairOf(Guid x, Guid y) => x.CompareTo(y) <= 0 ? (x, y) : (y, x);

    // the waits and the pairs that met are forgotten when they have run out
    private void Prune(TimeSpan now)
    {
        if (_refusedUntil.Count > 0)
        {
            _scratchAccounts.Clear();
            foreach (var (account, wait) in _refusedUntil)
            {
                if (wait.Until <= now) _scratchAccounts.Add(account);
            }

            foreach (var account in _scratchAccounts) _refusedUntil.Remove(account);
        }

        if (_recent.Count > 0)
        {
            _scratchPairs.Clear();
            foreach (var (pair, at) in _recent)
            {
                if (now - at >= RecentPairs) _scratchPairs.Add(pair);
            }

            foreach (var pair in _scratchPairs) _recent.Remove(pair);
        }
    }

    private void Tell(Entry e, Text text)
    {
        foreach (var id in e.Ids) people.Tell(id, text);
    }

    // busy (a trade, a dungeon, a war, a dialog): skipped while it lasts, and out of the queue when it lasts too long
    private void Busy(Entry entry, TimeSpan now)
    {
        if (entry.Called) return;
        Text? why = null;
        foreach (var id in entry.Ids)
        {
            if (people.WhyNot(id) is { } t)
            {
                why = t;
                break;
            }
        }

        if (why is null)
        {
            entry.BusySince = null;
            return;
        }

        entry.BusySince ??= now;
        if (now - entry.BusySince < TimeSpan.FromSeconds(options.BusySeconds)) return;
        foreach (var id in entry.Ids)
        {
            people.Tell(id, ArenaTexts.Dropped);
            if (!ReferenceEquals(why, Text.None)) people.Tell(id, why);
        }

        _queue.Remove(entry);
    }

    private static bool Ready(Entry e, TimeSpan now) => !e.Called && e.BusySince is null && e.RetryAt <= now;

    // never opponents: two characters of one account, or of one party that queue alone
    private static bool Related(Entry a, Entry b)
    {
        for (var i = 0; i < a.Ids.Length; i++)
        {
            for (var j = 0; j < b.Ids.Length; j++)
            {
                if (a.Ids[i] == b.Ids[j] || a.Accounts[i] == b.Accounts[j] || (a.Parties[i] != 0 && a.Parties[i] == b.Parties[j])) return true;
            }
        }

        return false;
    }

    private bool Recent(Entry a, Entry b, TimeSpan now)
    {
        foreach (var x in a.Accounts)
        {
            foreach (var y in b.Accounts)
            {
                if (_recent.TryGetValue(PairOf(x, y), out var at) && now - at < RecentPairs) return true;
            }
        }

        return false;
    }

    private void Pair(TimeSpan now)
    {
        for (var i = 0; i < _queue.Count; i++)
        {
            if (matches.Running + _calls.Count >= options.MaxMatches) return; // the eleventh waits, and the queue keeps its order
            var first = _queue[i];
            if (!Ready(first, now)) continue;
            var waited = now - first.Since;
            var other = waited >= TimeSpan.FromSeconds(options.OtherRankingAfterSeconds);
            var distance = 100 + 50 * (int)(waited.TotalSeconds / 10);
            Entry? best = null, bestRecent = null;
            for (var j = 0; j < _queue.Count; j++)
            {
                var e = _queue[j];
                if (e == first || e.Size != first.Size || !Ready(e, now) || Related(first, e)) continue;
                var same = e.Range == first.Range;
                if (!(same ? Math.Abs(e.Points - first.Points) <= distance : other)) continue;
                // the same two do not meet again within 10 minutes if there is anybody else
                ref var slot = ref (Recent(first, e, now) ? ref bestRecent : ref best);
                if (slot is null || Better(first, e, slot)) slot = e;
            }

            var chosen = best ?? bestRecent;
            if (chosen is not null) MakeCall(first, chosen, first.Range != chosen.Range, now);
        }
    }

    // the same ranking first, then the closest in points, then the one who waits longer
    private static bool Better(Entry first, Entry candidate, Entry current)
    {
        var (cs, ks) = (candidate.Range == first.Range, current.Range == first.Range);
        if (cs != ks) return cs;
        var (cd, kd) = (Math.Abs(candidate.Points - first.Points), Math.Abs(current.Points - first.Points));
        return cd != kd ? cd < kd : candidate.Since < current.Since;
    }

    private void MakeCall(Entry a, Entry b, bool noPoints, TimeSpan now)
    {
        a.Called = b.Called = true;
        var call = new Call(a, b, now + TimeSpan.FromSeconds(options.AnswerSeconds), noPoints);
        _calls.Add(call);
        Say(a, b, call);
        Say(b, a, call);
    }

    // only class and level: the name of the opponent appears when the match begins
    private void Say(Entry to, Entry against, Call call)
    {
        var who = new ArenaWho([.. against.Ids.Select(id => people.Find(id) is { } p ? (p.Class, p.Level) : default)]);
        foreach (var id in to.Ids)
        {
            people.Tell(id, ArenaTexts.Called, who, options.AnswerSeconds);
            if (call.NoPoints) people.Tell(id, ArenaTexts.NoPoints);
        }
    }

    // nobody answered, or somebody said no or left: he leaves the queue, and his account waits; the others go back to it, with the place they had
    private void Refuse(Call call, uint[] culprits, bool punish)
    {
        _calls.Remove(call);
        var now = Now;
        foreach (var entry in new[] { call.A, call.B })
        {
            entry.Called = false;
            var guilty = false;
            foreach (var id in culprits)
            {
                var at = Array.IndexOf(entry.Ids, id);
                if (at < 0) continue;
                guilty = true;
                if (punish)
                {
                    // the account is the entry's own: a player who logs out is already out of the world when this runs
                    _refusedUntil[entry.Accounts[at]] = (now.Add(TimeSpan.FromMinutes(options.RefuseMinutes)), ArenaTexts.Wait);
                    people.Tell(id, ArenaTexts.Wait, options.RefuseMinutes);
                }
            }

            if (guilty) _queue.Remove(entry);
            else Tell(entry, ArenaTexts.Refused);
        }
    }

    /// <summary>The queue stops for good until the restart (matches that never end): everybody in it is told and leaves it</summary>
    public void Halt()
    {
        _halted = true;
        foreach (var entry in _queue) Tell(entry, ArenaTexts.Halted);
        _queue.Clear();
        _calls.Clear();
    }

    private static ArenaSide Side(Entry e) => new(e.Ids, e.Accounts, e.Points, e.Range);

    /// <summary>The account cannot queue for <paramref name="minutes"/> (it left a match before the first round)</summary>
    public void WaitFor(Guid account, uint id, int minutes)
    {
        _refusedUntil[account] = (Now.Add(TimeSpan.FromMinutes(minutes)), ArenaTexts.LeftEarlyWait);
        people.Tell(id, ArenaTexts.LeftEarly, minutes);
    }

    /// <summary>
    /// A match ended before the first round without these leaving: they go back to the queue, at its head, with the points they had. Not if one
    /// of them is not in the game, or is in the queue already
    /// </summary>
    public void Requeue(ArenaSide side)
    {
        var parties = new uint[side.Ids.Length];
        for (var i = 0; i < side.Ids.Length; i++)
        {
            if (people.Find(side.Ids[i]) is not { } p || EntryOf(side.Ids[i]) is not null) return;
            parties[i] = p.PartyLeader;
        }

        _queue.Insert(0, new Entry(side.Ids, side.Accounts, parties, side.Ids.Length, side.Points, side.Range, Now));
        Tell(_queue[0], ArenaTexts.OpponentLeft);
    }

    private void Start(Call call)
    {
        _calls.Remove(call);
        var now = Now;
        var rounds = call.A.Size == 2 ? options.PairRoundSeconds : options.RoundSeconds;
        MatchStartResult result;
        try
        {
            result = matches.TryStart(call.A.Ids, call.B.Ids, rounds, Site);
        }
        catch (Exception e)
        {
            logger?.LogError(e, "The arena could not start a match of {A} against {B}", string.Join('+', call.A.Ids), string.Join('+', call.B.Ids));
            result = new MatchStartResult(false, 0, Text.None);
        }

        if (result.Started)
        {
            foreach (var x in call.A.Accounts)
            {
                foreach (var y in call.B.Accounts) _recent[PairOf(x, y)] = now;
            }

            _queue.Remove(call.A);
            _queue.Remove(call.B);
            people.MatchStarted(result.Number, new ArenaMatchInfo(call.A.Size, call.NoPoints, Side(call.A), Side(call.B)));
            return;
        }

        foreach (var entry in new[] { call.A, call.B })
        {
            entry.Called = false;
            if (result.PlayerId != 0 && Has(entry, result.PlayerId))
            {
                Tell(entry, ArenaTexts.CannotStart);
                if (result.Why is { } why && !ReferenceEquals(why, Text.None)) people.Tell(result.PlayerId, why);
                _queue.Remove(entry);
            }
            else
            {
                entry.RetryAt = now + CannotStartRetry;
                Tell(entry, ArenaTexts.Cancelled);
            }
        }
    }
}
