using Pallasite.API.Features;

namespace Pallasite.Features.Arena;

/// <summary>One side of a match as the queue made it: who, their accounts, the points it was paired with (the average of a pair) and the ranking it is in (0 or 1)</summary>
internal sealed record ArenaSide(uint[] Ids, Guid[] Accounts, int Points, int Range);

/// <summary>What the queue knows of a match that started, kept until its result comes</summary>
internal sealed record ArenaMatchInfo(int Size, bool NoPoints, ArenaSide A, ArenaSide B);

/// <summary>What a result does: the changes of the table and the entries of the last matches (one write), who waits before queueing again, and who goes back to the head of the queue</summary>
internal sealed record ArenaPlan(IReadOnlyList<ScoreChange> Changes, IReadOnlyList<(Guid Account, uint Id, int Minutes)> Waits, IReadOnlyList<ArenaSide> Requeue,
    IReadOnlyList<ScoreEntry> Entries)
{
    public static readonly ArenaPlan Nothing = new([], [], [], []);
}

/// <summary>
/// The rules of section 5 for one result, with no I/O and on the tick: a match counts once (by its number), not at all if it was aborted or
/// the season is closed, and moves no points if it ended before the first round (the one who left waits, the others go back to the queue) or
/// the two rankings met. The same opponents on one day (the day changes at <see cref="ArenaSeason.DayChangesAtHour"/>) count 100 %, then 50 %,
/// then not at all, <b>per pair of accounts</b> across the teams, so changing the partner does not help. In memory: a restart forgets the day's counts
/// </summary>
internal sealed class ArenaLedger(ArenaOptions options, TimeZoneInfo zone)
{
    private readonly HashSet<int> _settled = [];
    private readonly Dictionary<(DateOnly Day, Guid A, Guid B), int> _met = [];
    private readonly Dictionary<Guid, (DateOnly Day, int Times)> _left = [];

    /// <summary>The name of a list of a ranking and a size: <c>points-50-1</c>, <c>wins-75-2</c></summary>
    internal static string List(ArenaOptions o, string kind, int range, int size) => $"{kind}-{(range == 0 ? o.MinLevel : o.UpperFrom)}-{size}";

    internal DateOnly Day(DateTimeOffset now) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime.AddHours(-options.Season.DayChangesAtHour));

    public ArenaPlan Plan(MatchEnded e, ArenaMatchInfo info, DateTimeOffset now)
    {
        if (e.Aborted) return ArenaPlan.Nothing;
        if (_settled.Count > 10_000) _settled.Clear(); // a result reported twice does not come that much later
        if (!_settled.Add(e.Number)) return ArenaPlan.Nothing;
        var day = Day(now);
        NewDay(day);
        // a leave and its wait are a rule of the open season; with it closed (a beta) the matches run, count for the record and move no points
        if (!e.Fought) return options.Season.Open ? EarlyLeave(e, info, day) : ArenaPlan.Nothing;

        var o = options;
        var size = info.Size;
        var result = (A: e.Winner == 0 ? (byte)0 : e.Winner == 1 ? (byte)1 : (byte)2, B: e.Winner == 1 ? (byte)0 : e.Winner == 0 ? (byte)1 : (byte)2);
        if (info.NoPoints)
        {
            // two rankings met: it moves no points and counts for no record, no streak (a high player would get wins from a low second character, and a new
            // one would reach the listing with no risk); it is only in the last matches of both. It does not count for the limit of the same opponents either
            var only = new List<ScoreEntry>(info.A.Ids.Length * 2);
            Entries(only, info.A, info.B, 0, result.A, o, size);
            Entries(only, info.B, info.A, 0, result.B, o, size);
            return new ArenaPlan([], [], [], only);
        }

        var earlier = 0;
        foreach (var a in info.A.Accounts)
        {
            foreach (var b in info.B.Accounts) earlier = Math.Max(earlier, _met.GetValueOrDefault(Key(day, a, b)));
        }

        foreach (var a in info.A.Accounts)
        {
            foreach (var b in info.B.Accounts) _met[Key(day, a, b)] = _met.GetValueOrDefault(Key(day, a, b)) + 1;
        }

        var share = ArenaRating.Share(earlier);
        if (share == 0) return ArenaPlan.Nothing; // not counted at all: nor for the matches that list a character

        var scoreA = e.Winner switch { 0 => 1.0, 1 => 0.0, _ => 0.5 };
        // with the season closed the points are off: the rest of the record is kept
        var gain = o.Season.Open ? ArenaRating.Change(info.A.Points, info.B.Points, scoreA, share) : 0; // what A gains and B loses (the table keeps it from below 0)
        var firstMeeting = earlier == 0; // a win adds to a streak only at the first meeting of the same opponents in a day: a loss ends it at any
        var changes = new List<ScoreChange>(info.A.Ids.Length * 10);
        var entries = new List<ScoreEntry>(info.A.Ids.Length * 2);
        Side(changes, info.A, o.Season.Open, gain, result.A, firstMeeting, o, size);
        Side(changes, info.B, o.Season.Open, -gain, result.B, firstMeeting, o, size);
        Entries(entries, info.A, info.B, o.Season.Open ? gain : 0, result.A, o, size);
        Entries(entries, info.B, info.A, o.Season.Open ? -gain : 0, result.B, o, size);
        return new ArenaPlan(changes, [], [], entries);
    }

    /// <summary>Result 0 won, 1 lost, 2 drawn: a win adds to the streak (at a first meeting), anything else ends it, and the best follows it. Each side writes to its own ranking</summary>
    private static void Side(List<ScoreChange> changes, ArenaSide side, bool points, int add, byte result, bool streakCounts, ArenaOptions o, int size)
    {
        foreach (var id in side.Ids)
        {
            if (points) changes.Add(new ScoreChange(List(o, "points", side.Range, size), id, add, ArenaRating.Start));
            changes.Add(new ScoreChange(List(o, "matches", side.Range, size), id, 1));
            if (result == 0) changes.Add(new ScoreChange(List(o, "wins", side.Range, size), id, 1));
            else if (result == 1) changes.Add(new ScoreChange(List(o, "losses", side.Range, size), id, 1));
            var streak = List(o, "streak", side.Range, size);
            if (result != 0) changes.Add(ScoreChange.SetTo(streak, id, 0));
            else if (streakCounts) changes.Add(new ScoreChange(streak, id, 1));
            else continue; // a win at a second meeting: the streak and the best stay
            changes.Add(ScoreChange.RaiseTo(List(o, "best", side.Range, size), id, streak));
        }
    }

    private static void Entries(List<ScoreEntry> entries, ArenaSide side, ArenaSide other, int points, byte result, ArenaOptions o, int size)
    {
        foreach (var id in side.Ids) entries.Add(new ScoreEntry(List(o, "last", side.Range, size), id, other.Ids[0], points, result));
    }

    // nothing moves; who left (or did not come) waits, longer each time on one evening; the sides with nobody gone go back to the head
    private ArenaPlan EarlyLeave(MatchEnded e, ArenaMatchInfo info, DateOnly day)
    {
        var waits = new List<(Guid, uint, int)>();
        var requeue = new List<ArenaSide>();
        foreach (var side in new[] { info.A, info.B })
        {
            var gone = false;
            for (var i = 0; i < side.Ids.Length; i++)
            {
                if (!e.Left.Contains(side.Ids[i])) continue;
                gone = true;
                var times = (_left.TryGetValue(side.Accounts[i], out var before) && before.Day == day ? before.Times : 0) + 1;
                _left[side.Accounts[i]] = (day, times);
                var minutes = Math.Min(60, options.Season.LeaveWaitMinutes * times);
                if (minutes > 0) waits.Add((side.Accounts[i], side.Ids[i], minutes));
            }

            if (!gone) requeue.Add(side);
        }

        return new ArenaPlan([], waits, requeue, []);
    }

    private static (DateOnly, Guid, Guid) Key(DateOnly day, Guid a, Guid b) => a.CompareTo(b) <= 0 ? (day, a, b) : (day, b, a);

    private DateOnly _today;

    // when the day changes, the counts and the leaves of the days before go: the limit of a day is of one day
    private void NewDay(DateOnly today)
    {
        if (today == _today) return;
        _today = today;
        foreach (var key in _met.Keys.Where(k => k.Day < today).ToList()) _met.Remove(key);
        foreach (var key in _left.Where(x => x.Value.Day < today).Select(x => x.Key).ToList()) _left.Remove(key);
    }

    internal int Remembered => _met.Count + _left.Count;
}
