using Pallasite.API;
using Pallasite.API.Features;

namespace Pallasite.Features.Arena;

/// <summary>Who is in the game, for the queue: the level and the party of a player</summary>
internal readonly record struct ArenaPerson(uint Id, string Name, byte Level, uint PartyLeader, IReadOnlyList<uint> Party);

/// <summary>What the queue asks of the world. A fake one in the tests; the real one (<see cref="Arena"/>) is the core's world and parties</summary>
internal interface IArenaPeople
{
    ArenaPerson? Find(uint id);

    /// <summary>The check of the core (<see cref="IPlayerCheck"/>): null if he may be put in a match now</summary>
    Text? WhyNot(uint id);

    void Tell(uint id, Text text, params object[] args);
}

internal readonly record struct ArenaRefusal(Text Text, object? Arg = null);

/// <summary>
/// The queue (docs/design/arenas.md, sections 2 and 4), on the tick, with the clock it is given. One queue, two sizes that never mix. The oldest
/// waiting is looked at first and gets the closest one in points; the distance accepted grows with the wait, and after a while the other
/// ranking is accepted too (a match that moves no points). A match is called, each player answers, and it starts in one step of the core.
/// </summary>
internal sealed class ArenaQueue(ArenaOptions options, ArenaSchedule schedule, IArenaPeople people, IArenaMatches matches)
{
    private sealed class Entry(uint[] ids, int size, int points, int range, DateTimeOffset since)
    {
        public uint[] Ids { get; } = ids;
        public int Size { get; } = size;
        public int Points { get; } = points;
        public int Range { get; } = range;
        public DateTimeOffset Since { get; } = since;
        public bool Called;
        public DateTimeOffset? BusySince;
        public DateTimeOffset RetryAt;
    }

    private sealed class Call(Entry a, Entry b, DateTimeOffset expires, bool noPoints)
    {
        public Entry A { get; } = a;
        public Entry B { get; } = b;
        public DateTimeOffset Expires { get; } = expires;
        public bool NoPoints { get; } = noPoints;
        public HashSet<uint> Yes { get; } = [];
    }

    private static readonly TimeSpan RecentPairs = TimeSpan.FromMinutes(10), CannotStartRetry = TimeSpan.FromSeconds(10);
    private readonly List<Entry> _queue = [];
    private readonly List<Call> _calls = [];
    private readonly Dictionary<uint, DateTimeOffset> _refusedUntil = [];
    private readonly Dictionary<(uint, uint), DateTimeOffset> _recent = [];
    private int _running;

    public int Waiting => _queue.Count;
    public int Calls => _calls.Count;
    public int Running => _running;

    /// <summary>The queue of a player, or null: why he cannot enter now. Nothing changes</summary>
    public ArenaRefusal? Check(uint id, int size, DateTimeOffset now)
    {
        if (!schedule.IsOpen(now))
            return new ArenaRefusal(ArenaTexts.Closed, schedule.NextOpening(now) is { } next ? schedule.Local(next) : "-");
        if (people.Find(id) is not { } me) return new ArenaRefusal(Text.None);
        if (size is not (1 or 2)) return new ArenaRefusal(ArenaTexts.Usage);
        if (InQueue(id)) return new ArenaRefusal(ArenaTexts.AlreadyIn);
        if (_refusedUntil.TryGetValue(id, out var until) && until > now)
            return new ArenaRefusal(ArenaTexts.Wait, (int)Math.Ceiling((until - now).TotalMinutes));
        if (size == 2 && (me.Party.Count != 2 || me.PartyLeader != id)) return new ArenaRefusal(ArenaTexts.NeedPair);
        foreach (var member in size == 2 ? me.Party : [id])
        {
            if (people.Find(member) is not { } p) return new ArenaRefusal(ArenaTexts.NeedPair);
            if (p.Level < options.MinLevel) return new ArenaRefusal(ArenaTexts.TooLow, options.MinLevel);
            if (InQueue(member)) return new ArenaRefusal(ArenaTexts.AlreadyIn);
            if (people.WhyNot(member) is { } why) return new ArenaRefusal(why);
        }

        return null;
    }

    /// <summary>Puts the player (and his partner) in the queue with the points of the ranking he is in, or says why not</summary>
    public ArenaRefusal? Enter(uint id, int size, int points, DateTimeOffset now)
    {
        if (Check(id, size, now) is { } refusal) return refusal;
        var me = people.Find(id)!.Value;
        var ids = size == 2 ? [.. me.Party] : new[] { id };
        var level = ids.Max(m => people.Find(m)!.Value.Level);
        _queue.Add(new Entry(ids, size, points, level >= options.UpperFrom ? 1 : 0, now));
        foreach (var m in ids) people.Tell(m, ArenaTexts.Entered, size);
        return null;
    }

    private bool InQueue(uint id) => _queue.Any(e => e.Ids.Contains(id));

    public bool Leave(uint id)
    {
        var entry = _queue.FirstOrDefault(e => e.Ids.Contains(id));
        if (entry is null) return false;
        Drop(entry, null);
        return true;
    }

    /// <summary>One player says yes or no to the call he is in. False: there is none</summary>
    public bool Answer(uint id, bool yes, DateTimeOffset now)
    {
        var call = _calls.FirstOrDefault(c => c.A.Ids.Contains(id) || c.B.Ids.Contains(id));
        if (call is null) return false;
        if (!yes)
        {
            Refuse(call, now, [id]);
            return true;
        }

        call.Yes.Add(id);
        people.Tell(id, ArenaTexts.Answered);
        if (call.A.Ids.Concat(call.B.Ids).All(call.Yes.Contains)) Start(call, now);
        return true;
    }

    /// <summary>A match of the arena ended</summary>
    public void Ended()
    {
        if (_running > 0) _running--;
    }

    /// <summary>A player left the game</summary>
    public void Gone(uint id, DateTimeOffset now)
    {
        if (_calls.FirstOrDefault(c => c.A.Ids.Contains(id) || c.B.Ids.Contains(id)) is { } call) Refuse(call, now, [id], punish: false);
        Leave(id);
    }

    /// <summary>Once a second</summary>
    public void Tick(DateTimeOffset now)
    {
        if (!schedule.IsOpen(now))
        {
            foreach (var entry in _queue.Where(e => !e.Called).ToList()) Drop(entry, ArenaTexts.ClosedNow);
        }

        foreach (var entry in _queue.ToList())
        {
            if (!_queue.Contains(entry)) continue;
            if (entry.Ids.Any(id => people.Find(id) is null)) // somebody is not in the game
            {
                if (!entry.Called) Drop(entry, null);
                continue;
            }

            Busy(entry, now);
        }

        foreach (var call in _calls.ToList())
        {
            if (call.Expires <= now) Refuse(call, now, [.. call.A.Ids.Concat(call.B.Ids).Where(id => !call.Yes.Contains(id))]);
        }

        if (schedule.IsOpen(now)) Pair(now);
    }

    // busy (a trade, a dungeon, a war, a dialog): skipped while it lasts, and out of the queue when it lasts too long
    private void Busy(Entry entry, DateTimeOffset now)
    {
        if (entry.Called) return;
        var why = entry.Ids.Select(id => (id, text: people.WhyNot(id))).FirstOrDefault(x => x.text is not null);
        if (why.text is null)
        {
            entry.BusySince = null;
            return;
        }

        entry.BusySince ??= now;
        if (now - entry.BusySince < TimeSpan.FromSeconds(options.BusySeconds)) return;
        foreach (var id in entry.Ids)
        {
            people.Tell(id, ArenaTexts.Dropped);
            if (people.WhyNot(id) is { } t && !ReferenceEquals(t, Text.None)) people.Tell(id, t);
        }

        Drop(entry, null);
    }

    private static bool Ready(Entry e, DateTimeOffset now) => !e.Called && e.BusySince is null && e.RetryAt <= now;

    private void Pair(DateTimeOffset now)
    {
        if (_running + _calls.Count >= options.MaxMatches) return; // the eleventh waits, and the queue keeps its order
        foreach (var first in _queue.Where(e => Ready(e, now)).ToList())
        {
            if (first.Called || _running + _calls.Count >= options.MaxMatches) continue;
            var waited = now - first.Since;
            var other = waited >= TimeSpan.FromSeconds(options.OtherRankingAfterSeconds);
            var distance = 100 + 50 * (int)(waited.TotalSeconds / 10);
            var candidates = _queue.Where(e => e != first && e.Size == first.Size && Ready(e, now) && !e.Ids.Intersect(first.Ids).Any() &&
                                               (e.Range == first.Range ? Math.Abs(e.Points - first.Points) <= distance : other))
                .OrderBy(e => e.Range == first.Range ? 0 : 1).ThenBy(e => Math.Abs(e.Points - first.Points)).ThenBy(e => e.Since).ToList();
            // the same two do not meet again within 10 minutes if there is anybody else
            var chosen = candidates.FirstOrDefault(e => !Recent(first, e, now)) ?? candidates.FirstOrDefault();
            if (chosen is null) continue;
            MakeCall(first, chosen, first.Range != chosen.Range, now);
        }
    }

    private bool Recent(Entry a, Entry b, DateTimeOffset now) =>
        a.Ids.SelectMany(x => b.Ids, (x, y) => (Math.Min(x, y), Math.Max(x, y))).Any(k => _recent.TryGetValue(k, out var at) && now - at < RecentPairs);

    private void MakeCall(Entry a, Entry b, bool noPoints, DateTimeOffset now)
    {
        a.Called = b.Called = true;
        var call = new Call(a, b, now.AddSeconds(options.AnswerSeconds), noPoints);
        _calls.Add(call);
        Say(a, b, call);
        Say(b, a, call);
    }

    private void Say(Entry to, Entry against, Call call)
    {
        var names = string.Join(" + ", against.Ids.Select(id => people.Find(id)?.Name ?? "?"));
        foreach (var id in to.Ids)
        {
            people.Tell(id, ArenaTexts.Called, names, options.AnswerSeconds);
            if (call.NoPoints) people.Tell(id, ArenaTexts.NoPoints);
        }
    }

    // nobody answered, or somebody said no: he leaves the queue and waits; the others go back to it, with the place they had
    private void Refuse(Call call, DateTimeOffset now, uint[] culprits, bool punish = true)
    {
        _calls.Remove(call);
        foreach (var entry in new[] { call.A, call.B })
        {
            entry.Called = false;
            if (!entry.Ids.Intersect(culprits).Any())
            {
                foreach (var id in entry.Ids) people.Tell(id, ArenaTexts.Refused);
                continue;
            }

            foreach (var id in entry.Ids.Where(culprits.Contains))
            {
                if (punish) _refusedUntil[id] = now.AddMinutes(options.RefuseMinutes);
                if (punish) people.Tell(id, ArenaTexts.Wait, options.RefuseMinutes);
            }

            Drop(entry, null);
        }
    }

    private void Start(Call call, DateTimeOffset now)
    {
        _calls.Remove(call);
        var rounds = call.A.Size == 2 ? options.PairRoundSeconds : options.RoundSeconds;
        MatchStartResult result;
        try
        {
            result = matches.TryStart(call.A.Ids, call.B.Ids, rounds);
        }
        catch (Exception)
        {
            result = new MatchStartResult(false, 0, Text.None);
        }

        if (result.Started)
        {
            _running++;
            foreach (var x in call.A.Ids)
            {
                foreach (var y in call.B.Ids) _recent[(Math.Min(x, y), Math.Max(x, y))] = now;
            }

            foreach (var entry in new[] { call.A, call.B }) _queue.Remove(entry);
            return;
        }

        foreach (var entry in new[] { call.A, call.B })
        {
            entry.Called = false;
            if (result.PlayerId != 0 && entry.Ids.Contains(result.PlayerId))
            {
                foreach (var id in entry.Ids) people.Tell(id, ArenaTexts.CannotStart);
                if (result.Why is { } why && !ReferenceEquals(why, Text.None)) people.Tell(result.PlayerId, why);
                Drop(entry, null);
            }
            else
            {
                entry.RetryAt = now + CannotStartRetry;
                foreach (var id in entry.Ids) people.Tell(id, ArenaTexts.Cancelled);
            }
        }
    }

    private void Drop(Entry entry, Text? text)
    {
        _queue.Remove(entry);
        if (text is null) return;
        foreach (var id in entry.Ids) people.Tell(id, text);
    }
}
