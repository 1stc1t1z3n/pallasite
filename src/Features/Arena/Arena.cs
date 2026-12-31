using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Pallasite.API;
using Pallasite.API.Features;
using Pallasite.API.Extensions;
using Pallasite.API.Game.Party;
using Pallasite.API.Game.Types.Players;
using Pallasite.API.Game.World;
using Pallasite.API.Packets;
using Pallasite.Game;

namespace Pallasite.Features.Arena;

/// <summary>
/// The queue of the arena in the real world: the players and parties of the core, the check and the matches of the contract, the clock of the
/// server once a second. Hears that a player left the game and that a match ended. Nothing starts a match until the copy of the core exists
/// (<see cref="IArenaMatches.TryStart"/> says so): the queue keeps everybody and tries again.
/// </summary>
internal sealed class Arena : IArenaPeople, IOn<PlayerLeft>, IOn<MatchEnded>, IOn<PlayerAskedNotices>
{
    private const int StartPoints = ArenaRating.Start;
    private readonly IWorld _world;
    private readonly IPartyManager _parties;
    private readonly IArenaMatches _matches;
    private readonly HashSet<uint> _reading = []; // players whose points are being read: one read in flight for each
    private readonly IScores _scores;
    private readonly TimeProvider _time;
    private readonly ArenaOptions _options;
    private readonly ILogger<Arena> _logger;
    private readonly ArenaLedger _ledger;
    private readonly Dictionary<int, (ArenaMatchInfo Info, long At)> _matchInfo = []; // by match number, from the start to the result (when it started, for the watch)
    // what /arena me read, for 30 seconds. On the tick only: the awaits of the commands and of the write come back to it
    private readonly Dictionary<uint, (long At, IReadOnlyDictionary<string, int> Points)> _me = [];
    private int _writing; // points on their way to the database: what is read now is not remembered, and the memory goes when they are in
    private int _written; // the writes that ended: a read that one of them passed is not remembered either
    private readonly Dictionary<string, Task<IReadOnlyList<ScoreLine>>> _topReading = []; // one read at a time for a list
    private static readonly TimeSpan Remembered = TimeSpan.FromSeconds(30), NeverEnded = TimeSpan.FromMinutes(10);
    private bool _halted;
    private readonly HashSet<uint> _resultKnown = []; // fighters of a match whose result stands: leaving then is no defeat. Cleared when one starts another
    private readonly Dictionary<string, (long At, IReadOnlyList<ScoreLine> Lines)> _top = [];

    public Arena(IOptions<ArenaOptions> options, IGameTimers timers, IWorld world, IPartyManager parties,
        IArenaMatches matches, IScores scores, TimeProvider time, ILogger<Arena> logger)
    {
        (_options, _world, _parties, _matches, _scores, _time, _logger) = (options.Value, world, parties, matches, scores, time, logger);
        _ledger = new ArenaLedger(_options, TimeZoneInfo.FindSystemTimeZoneById(_options.TimeZone));
        Schedule = new ArenaSchedule(_options);
        Queue = new ArenaQueue(_options, Schedule, this, matches, time, logger);
        timers.Every(TimeSpan.FromSeconds(1), () =>
        {
            Queue.Tick();
            Watch();
            TellStates();
        });
        logger.LogInformation("The arena queue is on: level {Level} and above", _options.MinLevel);
    }

    internal ArenaQueue Queue { get; }
    internal ArenaSchedule Schedule { get; }

    public ArenaPerson? Find(uint id)
    {
        if (_world.GetPlayerByPid(id) is not { } p) return null;
        var party = _parties.GetPartyByMemberId(id);
        return new ArenaPerson(id, p.Player.AccountId, p.Name, p.Player.PlayerClass.GetClass(), p.Player.Level, party?.LeaderId ?? 0, party is null ? [id] : [.. party.Members.Select(m => m.Id)]);
    }

    /// <summary>Gives up the match he is in (it counts as lost for him): false if he is in none</summary>
    internal bool GiveUp(uint id, out bool resultStands)
    {
        resultStands = _resultKnown.Contains(id);
        return _matches.Leave(id);
    }

    public Text? WhyNot(uint id) => _world.GetPlayerByPid(id) is { } p ? _matches.WhyNot(p) : Text.None;

    public void Tell(uint id, Text text, params object[] args)
    {
        if (_world.GetPlayerByPid(id) is not { } p) return;
        var lang = p.Language;
        for (var i = 0; i < args.Length; i++)
        {
            if (args[i] is ArenaWho who) args[i] = who.Describe(lang);
            else if (args[i] is ArenaOpening opening) args[i] = opening.Describe(lang);
        }

        switch (args.Length)
        {
            case 0: p.SendText(text); break;
            case 1: p.SendText(text, args[0]); break;
            default: p.SendText(text, args[0], args[1]); break;
        }
    }

    /// <summary>The list of a ranking and a size: "points-50-1", "points-75-2"</summary>
    internal string List(int range, int size) => ArenaLedger.List(_options, "points", range, size);

    /// <summary>Reads the points (outside the tick) and enters; he comes back to the tick to do it</summary>
    public async Task EnterAsync(uint id, int size)
    {
        if (Queue.Check(id, size) is { } refusal)
        {
            Answer(id, refusal);
            return;
        }

        var me = Find(id)!.Value;
        var ids = size == 2 ? me.Party : [id];
        foreach (var m in ids)
        {
            if (_reading.Contains(m))
            {
                Answer(id, new ArenaRefusal(ArenaTexts.AlreadyIn));
                return;
            }
        }

        foreach (var m in ids) _reading.Add(m);
        var range = ids.Max(m => Find(m)?.Level ?? 0) >= _options.UpperFrom ? 1 : 0;
        var total = 0;
        try
        {
            foreach (var m in ids)
            {
                var points = await _scores.GetAsync(m);
                total += points.GetValueOrDefault(List(range, size), StartPoints);
            }
        }
        finally
        {
            foreach (var m in ids) _reading.Remove(m);
        }

        if (Queue.Enter(id, size, total / ids.Count) is { } late) Answer(id, late); // it changed while the points were read
    }

    internal void Answer(uint id, ArenaRefusal refusal)
    {
        if (ReferenceEquals(refusal.Text, Text.None)) return;
        if (refusal.Arg is null) Tell(id, refusal.Text);
        else Tell(id, refusal.Text, refusal.Arg);
    }

    // ---- the notices (kind 3 of the frame): the state of each player who is in the queue, a call or a match, told when it changes

    /// <summary>What a client is told of the arena. The seconds are not part of what changed: the client counts them on</summary>
    private readonly record struct ArenaState(byte State, byte Mode, ushort Seconds, byte Race1, ushort Level1, byte Race2, ushort Level2,
        byte Round, byte Own, byte Other, byte Rounds)
    {
        public bool Same(in ArenaState o) => (State, Mode, Race1, Level1, Race2, Level2, Round, Own, Other, Rounds) ==
                                              (o.State, o.Mode, o.Race1, o.Level1, o.Race2, o.Level2, o.Round, o.Own, o.Other, o.Rounds);
    }

    private readonly Dictionary<uint, ArenaState> _told = [];
    private readonly Dictionary<uint, ArenaState> _states = [];
    private readonly Dictionary<uint, ArenaState> _finals = []; // the state 4 of each fighter of a match that ended, with its last score
    /// <summary>The result state: the match is over and its final score stays in the row (the rounds played, the wins of each side, the most rounds)</summary>
    private static ArenaState Result(byte round, byte own, byte other, byte rounds) => new(4, 0, 0, 0, 0, 0, 0, round, own, other, rounds);

    private readonly List<ArenaQueue.ArenaSlot> _slots = [];
    private readonly List<uint> _gone = [];

    private (byte Race, ushort Level) Opponent(uint[] ids, int index)
    {
        if (index >= ids.Length || _world.GetPlayerByPid(ids[index]) is not { } p) return (0, 0);
        return ((byte)p.Player.PlayerClass, p.Player.Level);
    }

    /// <summary>Every second: who is in the queue, a call or a match now, and the states that differ from the last told (in memory, nothing read)</summary>
    private void TellStates()
    {
        _states.Clear();
        _slots.Clear();
        Queue.Slots(_slots);
        foreach (var slot in _slots)
        {
            _states[slot.Id] = slot.Called
                ? new ArenaState(2, (byte)slot.Size, (ushort)slot.Left, Opponent(slot.Opponents, 0).Race, Opponent(slot.Opponents, 0).Level,
                    Opponent(slot.Opponents, 1).Race, Opponent(slot.Opponents, 1).Level, 0, 0, 0, 0)
                : new ArenaState(1, (byte)slot.Size, (ushort)Math.Min(slot.Waited, ushort.MaxValue), 0, 0, 0, 0, 0, 0, 0, 0);
        }

        foreach (var (info, _) in _matchInfo.Values)
        {
            foreach (var id in info.A.Ids.Concat(info.B.Ids))
            {
                if (_matches.ViewOf(id) is not { } view) continue;
                _states[id] = view.Over
                    ? Result((byte)view.Round, (byte)view.OwnWins, (byte)view.OtherWins, (byte)view.Rounds) // the match is over, its result not yet heard: not "out" in between
                    : new ArenaState(3, (byte)info.Size, 0, 0, 0, 0, 0, (byte)view.Round, (byte)view.OwnWins, (byte)view.OtherWins, (byte)view.Rounds);
            }
        }

        foreach (var id in _resultKnown)
        {
            if (!_states.ContainsKey(id)) _states[id] = _finals.GetValueOrDefault(id, Result(0, 0, 0, 0));
        }

        foreach (var (id, state) in _states)
        {
            if (_told.TryGetValue(id, out var before) && before.Same(state)) continue;
            _told[id] = state;
            Send(id, state);
        }

        _gone.Clear();
        foreach (var id in _told.Keys)
        {
            if (!_states.ContainsKey(id)) _gone.Add(id);
        }

        foreach (var id in _gone)
        {
            _told.Remove(id);
            Send(id, default);
        }
    }

    private void Send(uint id, in ArenaState s)
    {
        if (_world.GetPlayerByPid(id) is not { } player) return;
        player.SendNotice(Notice.Arena(s.State, s.Mode, s.Seconds, (s.Race1, s.Level1), (s.Race2, s.Level2), s.Round, s.Own, s.Other, s.Rounds));
    }

    /// <summary>A client that asks for notices is told where it stands (what was last told, or out)</summary>
    public void On(in PlayerAskedNotices e)
    {
        var id = e.Player.Player.Id;
        Send(id, _told.GetValueOrDefault(id));
    }

    public void On(in PlayerLeft e)
    {
        _told.Remove(e.PlayerId);
        _finals.Remove(e.PlayerId);
        _resultKnown.Remove(e.PlayerId);
        _me.Remove(e.PlayerId);
        Queue.Gone(e.PlayerId);
    }

    /// <summary>
    /// Three matches that started and never ended (a result that does not come: the listener of the core was left out, or the match is stuck) close the
    /// queue: it would make matches that give nothing. It says so in the log, once, and the players in it are told it closed
    /// </summary>
    private void Watch()
    {
        if (_halted || _matchInfo.Count < 3) return;
        var now = _time.GetTimestamp();
        var stuck = 0;
        foreach (var (_, at) in _matchInfo.Values)
        {
            if (_time.GetElapsedTime(at, now) >= NeverEnded) stuck++;
        }

        if (stuck < 3) return;
        _halted = true;
        Queue.Halt();
        _logger.LogError("The arena queue is closed: {Count} matches started and never ended", stuck);
    }

    public void MatchStarted(int number, ArenaMatchInfo info)
    {
        foreach (var id in info.A.Ids.Concat(info.B.Ids))
        {
            _resultKnown.Remove(id);
            _finals.Remove(id);
        }
        _matchInfo[number] = (info, _time.GetTimestamp());
    }

    /// <summary>The result, on the tick: the plan is made here; the write leaves the tick</summary>
    public void On(in MatchEnded e)
    {
        var ended = e; // an 'in' parameter cannot be used after an await
        for (var side = 0; side < e.Teams.Count; side++)
        {
            foreach (var id in e.Teams[side])
            {
                _resultKnown.Add(id);
                // the last state told of the match has the most rounds; the wins are the final ones
                var rounds = _told.TryGetValue(id, out var last) && last.State == 3 ? last.Rounds : (byte)e.Rounds;
                _finals[id] = Result((byte)Math.Max(1, e.Rounds), (byte)e.Wins.ElementAtOrDefault(side), (byte)e.Wins.ElementAtOrDefault(1 - side), rounds);
            }
        }

        if (!_matchInfo.Remove(e.Number, out var started)) return; // a match of another feature
        var plan = _ledger.Plan(ended, started.Info, _time.GetUtcNow());
        foreach (var (account, id, minutes) in plan.Waits) Queue.WaitFor(account, id, minutes);
        foreach (var side in plan.Requeue) Queue.Requeue(side);
        foreach (var team in e.Teams)
        {
            foreach (var id in team) _me.Remove(id);
        }

        if (plan.Changes.Count > 0 || plan.Entries.Count > 0)
        {
            _writing++;
            _ = WriteAsync(e.Number, e.Teams, plan.Changes, plan.Entries);
        }
    }

    private async Task WriteAsync(int number, IReadOnlyList<IReadOnlyList<uint>> teams, IReadOnlyList<ScoreChange> changes, IReadOnlyList<ScoreEntry> entries)
    {
        try
        {
            if (!await _scores.AddAsync(changes, entries)) _logger.LogError("Arena match {Number}: the points could not be written; the log has them", number);
        }
#pragma warning disable CA1031 // a failed write is logged with the match; the tick goes on
        catch (Exception ex)
        {
            _logger.LogError(ex, "Arena match {Number}: the points could not be written", number);
        }
#pragma warning restore CA1031
        finally
        {
            _writing--;
            _written++;
            _top.Clear();
            _topReading.Clear(); // a read on its way may be of before: the next one asks again
            foreach (var team in teams)
            {
                foreach (var id in team) _me.Remove(id);
            }
        }
    }

    private int RangeOf(uint id) => (Find(id)?.Level ?? 0) >= _options.UpperFrom ? 1 : 0;

    /// <summary>The list of a ranking and a size, read at most every 30 seconds for everybody: one read at a time for a list that has expired, the ones who ask meanwhile wait for the same one</summary>
    private async Task<IReadOnlyList<ScoreLine>> ReadListAsync(int range, int size)
    {
        var list = ArenaLedger.List(_options, "points", range, size);
        if (_top.TryGetValue(list, out var cached) && _time.GetElapsedTime(cached.At) < Remembered) return cached.Lines;
        var written = _written;
        if (!_topReading.TryGetValue(list, out var reading))
        {
            reading = _scores.TopAsync(new ScoreQuery(list, ScoreQuery.MaxCount, range == 0 ? _options.MinLevel : _options.UpperFrom,
                range == 0 ? (byte)(_options.UpperFrom - 1) : byte.MaxValue, ArenaLedger.List(_options, "matches", range, size), _options.Season.MatchesToBeListed));
            _topReading[list] = reading;
        }

        try
        {
            var lines = await reading;
            if (_writing == 0 && written == _written) _top[list] = (_time.GetTimestamp(), lines);
            return lines;
        }
        finally
        {
            _topReading.Remove(list); // a failed read is tried again by the next one
        }
    }

    private readonly Dictionary<(uint Id, byte Kind), long> _asked = [];

    /// <summary>One ask of each kind of the window a second for a player: more is left unanswered, the window asks again when it needs</summary>
    private bool TooSoon(uint id, byte kind)
    {
        if (_asked.TryGetValue((id, kind), out var at) && _time.GetElapsedTime(at) < TimeSpan.FromSeconds(1)) return true;
        if (_asked.Count > 1000) _asked.Clear();
        _asked[(id, kind)] = _time.GetTimestamp();
        return false;
    }

    private static byte QueueClass(int waiting) => waiting <= 2 ? (byte)0 : waiting <= 6 ? (byte)1 : (byte)2;

    /// <summary>
    /// <c>/arena info [1|2]</c>, what the window of the arena asks when it opens: kind 6 for a client that asked for notices (his numbers in the
    /// ranking he is in, from the memory of the last 30 seconds), else what <c>/arena me</c> says in chat
    /// </summary>
    public async Task InfoAsync(uint id, int size)
    {
        if (_world.GetPlayerByPid(id) is not { NoticesAsked: true })
        {
            await MeAsync(id); // the original client reads chat
            return;
        }

        if (TooSoon(id, Notice.KindArenaInfo)) return;
        size = size == 2 ? 2 : 1;
        var range = RangeOf(id);
        var all = await ReadMineAsync(id);
        var open = _options.Season.Open; // closed: no list, no points, no rank, no place; the record is told all the same
        IReadOnlyList<ScoreLine> lines = open ? await ReadListAsync(range, size) : [];
        var recent = await _scores.RecentAsync(id, ArenaLedger.List(_options, "last", range, size));
        if (_world.GetPlayerByPid(id) is not { } player) return; // he left while it was read
        int Get(string kind, int fallback = 0) => all.GetValueOrDefault(ArenaLedger.List(_options, kind, range, size), fallback);
        var (matches, points, wins, losses) = (Get("matches"), open ? Get("points", StartPoints) : StartPoints, Get("wins"), Get("losses"));
        var rank = open ? _options.Season.RankOf(points, matches) : 0;
        var ranks = _options.Season.Effective;
        var next = rank >= 1 && rank < ranks.Count ? rank + 1 : 0;
        var place = lines.FirstOrDefault(l => l.PlayerId == id).Rank;
        _slots.Clear();
        Queue.Slots(_slots);
        int Waiting(int s) => _slots.Count(x => x.Size == s && !x.Called);
        var (day, weekend) = Schedule.Hours();
        static ushort U(int v) => (ushort)Math.Clamp(v, 0, ushort.MaxValue);
        // the season number and its days left are not kept by the server yet (the owner has not chosen): told as "none" (0, 65535)
        static byte B(int v) => (byte)Math.Clamp(v, 0, byte.MaxValue);
        player.SendNotice(Notice.ArenaInfo((byte)size, (byte)range, 0, ushort.MaxValue, (byte)rank, (uint)Math.Max(0, points), U(place),
            next == 0 ? (ushort)0 : U(ranks[next - 1].From - points), (byte)next, U(matches), U(wins), U(losses), U(matches - wins - losses), B(Get("streak")), B(Get("best")),
            QueueClass(Waiting(1)), QueueClass(Waiting(2)), day, weekend,
            [.. recent.Select(r => (r.OtherName, r.OtherLevel, r.Outcome, (short)Math.Clamp(r.Points, short.MinValue, short.MaxValue), (uint)new DateTimeOffset(r.At).ToUnixTimeSeconds()))],
            open ? (byte)1 : (byte)2));
    }

    /// <summary><c>/arena top [1|2]</c>: the first ten of the ranking he is in. The list is read at most every 30 seconds for everybody</summary>
    public async Task TopAsync(uint id, int size, int rangeAsked = 0)
    {
        var asked = _world.GetPlayerByPid(id) is { NoticesAsked: true };
        if (!_options.Season.Open && !asked)
        {
            Tell(id, ArenaTexts.SeasonClosed);
            return;
        }

        var range = rangeAsked is 1 or 2 ? rangeAsked - 1 : RangeOf(id);
        if (_world.GetPlayerByPid(id) is { NoticesAsked: true })
        {
            await SendRankingAsync(id, size == 2 ? 2 : 1, range);
            return;
        }

        var cached = (Lines: await ReadListAsync(range, size), At: 0L);
        Tell(id, ArenaTexts.TopHeader, size, range == 0 ? $"{_options.MinLevel}-{_options.UpperFrom - 1}" : $"{_options.UpperFrom}+");
        if (cached.Lines.Count == 0) Tell(id, ArenaTexts.TopEmpty);
        var language = _world.GetPlayerByPid(id)?.Language ?? Language.Pt;
        foreach (var line in cached.Lines.Take(10))
            Tell(id, ArenaTexts.Line, $"{line.Rank}. {line.Name} (nv {line.Level}) - {line.Value} - {_options.Season.RankName(_options.Season.RankOf(line.Value, int.MaxValue), language)}");
    }

    /// <summary>Kind 7: the whole list of a ranking (at most 100 rows) in frames of <see cref="Notice.ArenaRowsPerFrame"/> rows, with his own place and points in each</summary>
    private async Task SendRankingAsync(uint id, int size, int range)
    {
        if (TooSoon(id, Notice.KindArenaRanking)) return;
        IReadOnlyList<ScoreLine> lines = _options.Season.Open ? await ReadListAsync(range, size) : []; // closed: an empty list
        var all = await ReadMineAsync(id);
        if (_world.GetPlayerByPid(id) is not { } player) return;
        var own = lines.FirstOrDefault(l => l.PlayerId == id).Rank;
        var ownPoints = !_options.Season.Open ? (uint)StartPoints : (uint)Math.Max(0, all.GetValueOrDefault(ArenaLedger.List(_options, "points", range, size), StartPoints));
        var pages = Math.Max(1, (lines.Count + Notice.ArenaRowsPerFrame - 1) / Notice.ArenaRowsPerFrame);
        for (var page = 0; page < pages; page++)
        {
            var rows = lines.Skip(page * Notice.ArenaRowsPerFrame).Take(Notice.ArenaRowsPerFrame)
                .Select(l => ((ushort)Math.Min(l.Rank, ushort.MaxValue), l.Name, l.Level, (uint)Math.Max(0, l.Value), l.Class, l.Guild)).ToList();
            player.SendNotice(Notice.ArenaRanking((byte)size, (byte)range, (byte)page, (byte)pages, (byte)lines.Count, (ushort)Math.Min(own, ushort.MaxValue), ownPoints, rows));
        }
    }

    private async Task<IReadOnlyDictionary<string, int>> ReadMineAsync(uint id)
    {
        if (_me.TryGetValue(id, out var mine) && _time.GetElapsedTime(mine.At) < Remembered) return mine.Points;
        var written = _written;
        mine = (_time.GetTimestamp(), await _scores.GetAsync(id));
        if (_world.GetPlayerByPid(id) is not null && _writing == 0 && written == _written) _me[id] = mine; // not for a character who left meanwhile, nor while the points of a match are being written
        return mine.Points;
    }

    /// <summary><c>/arena me</c>: his points, rank and record in both sizes of the ranking he is in</summary>
    public async Task MeAsync(uint id)
    {
        if (!_options.Season.Open)
        {
            Tell(id, ArenaTexts.SeasonClosed);
            return;
        }

        var range = RangeOf(id);
        var all = await ReadMineAsync(id);
        var language = _world.GetPlayerByPid(id)?.Language ?? Language.Pt;
        Tell(id, ArenaTexts.MeHeader, range == 0 ? $"{_options.MinLevel}-{_options.UpperFrom - 1}" : $"{_options.UpperFrom}+");
        for (var size = 1; size <= 2; size++)
        {
            int Get(string kind, int fallback = 0) => all.GetValueOrDefault(ArenaLedger.List(_options, kind, range, size), fallback);
            var matches = Get("matches");
            var points = Get("points", StartPoints);
            var rank = _options.Season.RankName(_options.Season.RankOf(points, matches), language);
            var record = matches == 0 ? ArenaTexts.NoMatchesYet.Format(language) : $"{rank}, {ArenaTexts.Record.Format(language, Get("wins"), Get("losses"))}";
            Tell(id, ArenaTexts.Line, ArenaTexts.MeLine.Format(language, ArenaTexts.Mode.Format(language, size), points, record));
        }
    }
}
