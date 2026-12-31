using Microsoft.Extensions.Logging;

namespace Pallasite.Game.Matches;

/// <summary>How long each part of a match lasts, and how many rounds it has (docs/design/combat/arenas.md, section 2)</summary>
public sealed record MatchSettings
{
    public TimeSpan Waiting { get; init; } = TimeSpan.FromSeconds(60);
    public TimeSpan Countdown { get; init; } = TimeSpan.FromSeconds(10);
    public TimeSpan Round { get; init; } = TimeSpan.FromSeconds(90);
    public TimeSpan Ended { get; init; } = TimeSpan.FromSeconds(15);
    public int RoundsToWin { get; init; } = 2;
    public int MaxRounds { get; init; } = 3;

    /// <summary>The longest a match lives, whatever happens: it is closed then</summary>
    public TimeSpan MaxLife => Waiting + MaxRounds * (Countdown + Round) + Ended + TimeSpan.FromSeconds(30);
}

/// <summary>What the match looks at in a character, each tick. Not present: not in the game, or not in the copy (yet, or any more)</summary>
public readonly record struct MatchFighter(bool Present, bool Standing, long Health, long MaxHealth);

/// <summary>The result of a match, sent once (the event MatchEnded of the design). <see cref="Winner"/> is the team (0 or 1), or -1 for nobody</summary>
public sealed record MatchResult(int Number, IReadOnlyList<IReadOnlyList<uint>> Teams, int Winner, int Rounds, IReadOnlyList<int> Wins,
    IReadOnlyList<uint> Left, bool Aborted, bool Fought = true, IReadOnlyDictionary<uint, string>? Names = null);

/// <summary>What a match asks of the world. The copy and the warps join it later; the manager does not know them</summary>
public interface IMatchHost
{
    MatchFighter Fighter(uint characterId);

    /// <summary>A round is about to begin: stand everybody up, full life and SP, no bad effects, at the start point of the team</summary>
    void PrepareRound(Match match);

    /// <summary>The opponents are announced with the duel packet (<paramref name="on"/>) or taken back</summary>
    void Announce(Match match, bool on);

    /// <summary>A round ended: <paramref name="winner"/> is the team (0 or 1) or -1 for nobody, and <see cref="Match.Wins"/> has the standing already</summary>
    void RoundEnded(Match match, int winner)
    {
    }

    /// <summary>Seconds left of the wait before a round, once for each second (the chat)</summary>
    void Countdown(Match match, int seconds);

    /// <summary>The character goes: to the exit, standing up. Called once for each, however the match ended or he left</summary>
    void Release(Match match, uint characterId);

    /// <summary>The match is closed and everybody released: what it used (its copy) is let go</summary>
    void Closed(Match match)
    {
    }

    /// <summary>The result, once, on the tick where it is known</summary>
    void Ended(MatchResult result);
}

/// <summary>
/// The life of the matches (AR-03), on the tick only: waiting, the countdown, the rounds, the result. A match has a longest life
/// (<see cref="MatchSettings.MaxLife"/>) and one end (<see cref="Close"/>) that runs by every way out: the result is sent, everybody
/// is freed and the match leaves the registry, even if the host throws. An error in one match closes that one and is logged; the others
/// go on in the same tick. <see cref="Update"/> allocates nothing while a match is waiting or in a round (rule 5).
/// </summary>
public sealed class MatchManager(MatchRegistry registry, IMatchHost host, MatchSettings? settings = null, ILogger<MatchManager>? logger = null)
{
    private readonly MatchSettings _s = settings ?? new MatchSettings();
    private readonly List<Match> _matches = [];

    public int Count => _matches.Count;

    internal IReadOnlyList<Match> Running => _matches;

    /// <summary>The match of the character ends now, with no winner, and everybody in it is freed; false when in none</summary>
    internal bool End(uint characterId)
    {
        if (registry.Of(characterId) is not { } match) return false;
        Close(match, aborted: true);
        return true;
    }

    /// <summary>The match of a character, and the most rounds it has</summary>
    internal Match? Of(uint characterId) => registry.Of(characterId);

    internal int MaxRounds => _s.MaxRounds;

    /// <summary>The clock of the last <see cref="Update"/> (or start)</summary>
    internal TimeSpan Now { get; private set; }

    /// <summary>
    /// Starts a match: false if a character is in another match already. <b>Nothing may start a match until the copy of the map exists</b>
    /// (DG-03): <see cref="IMatchHost.PrepareRound"/> and <see cref="IMatchHost.Release"/> are empty until then, so nobody would be stood up
    /// between the rounds and a dead player would stay dead. The only caller is <see cref="ArenaService"/>, which refuses to start.
    /// </summary>
    internal bool Start(Match match, TimeSpan now)
    {
        ArgumentNullException.ThrowIfNull(match);
        if (!registry.Add(match)) return false;
        match.Created = match.StateSince = Now = now;
        _matches.Add(match);
        return true;
    }

    /// <summary>
    /// A character leaves for good (quit, lost connection, warp, <c>/arena leave</c>): lost, and his place goes. It never throws: the
    /// logout goes through it, and a match that fails here is closed.
    /// </summary>
    public bool Leave(uint characterId, TimeSpan now)
    {
        if (registry.Of(characterId) is not { } match || match.State == MatchState.Closed) return false;
        try
        {
            Out(match, characterId);
            Check(match, now);
        }
        catch (Exception e)
        {
            logger?.LogError(e, "Match {Number}: it failed when {Character} left; it is closed", match.Number, characterId);
            Close(match, aborted: true);
        }

        return true;
    }

    /// <summary>The server stops: every match ends, with no winner, and everybody is freed</summary>
    public void Stop()
    {
        for (var i = _matches.Count - 1; i >= 0; i--) Close(_matches[i], aborted: true);
    }

    /// <summary>Once for each tick</summary>
    public void Update(TimeSpan now)
    {
        Now = now;
        for (var i = _matches.Count - 1; i >= 0; i--)
        {
            if (i >= _matches.Count) continue;
            var match = _matches[i];
            try
            {
                Step(match, now);
            }
            catch (Exception e)
            {
                logger?.LogError(e, "Match {Number}: it failed in the state {State}; it is closed and the others go on", match.Number, match.State);
                Close(match, aborted: true); // closed, never left for the next tick to fail again
            }
        }
    }

    private void Step(Match m, TimeSpan now)
    {
        if (now - m.Created >= _s.MaxLife && m.State != MatchState.Ended) Finish(m, now);

        var all = true; // every one who is still in has come
        for (var t = 0; t < 2; t++)
        {
            var team = m.Teams[t];
            for (var i = 0; i < team.Count; i++)
            {
                var id = team[i];
                if (m.Left.Contains(id)) continue;
                if (host.Fighter(id).Present) m.Arrived.Add(id);
                else if (m.State != MatchState.Waiting || m.Arrived.Contains(id)) Out(m, id); // not yet arrived is only waiting
                if (!m.Left.Contains(id) && !m.Arrived.Contains(id)) all = false;
            }
        }

        if (Check(m, now)) return;

        var inState = now - m.StateSince;
        switch (m.State)
        {
            case MatchState.Waiting:
                if (all || inState >= _s.Waiting)
                {
                    // the ones who did not come are out; a team with nobody has lost (Check)
                    for (var t = 0; t < 2; t++)
                    {
                        for (var i = 0; i < m.Teams[t].Count; i++)
                        {
                            var id = m.Teams[t][i];
                            if (!m.Left.Contains(id) && !m.Arrived.Contains(id)) Out(m, id);
                        }
                    }

                    if (!Check(m, now)) BeginCountdown(m, now);
                }

                break;
            case MatchState.Countdown:
                var left = (int)Math.Ceiling((_s.Countdown - inState).TotalSeconds);
                if (left != m.LastCount && left > 0) host.Countdown(m, m.LastCount = left);
                if (inState >= _s.Countdown) BeginRound(m, now);
                break;
            case MatchState.Round:
                Round(m, now, inState);
                break;
            case MatchState.Ended:
                if (inState >= _s.Ended) Close(m, aborted: false);
                break;
        }
    }

    private void BeginCountdown(Match m, TimeSpan now)
    {
        m.Round++;
        m.LastCount = 0;
        m.State = MatchState.Countdown;
        m.StateSince = now;
        host.PrepareRound(m);
    }

    private void BeginRound(Match m, TimeSpan now)
    {
        // the maximum of each one, from now: who leaves later keeps it in the sum of his team, with no life (the time of the round)
        for (var t = 0; t < 2; t++)
        {
            for (var i = 0; i < m.Teams[t].Count; i++)
            {
                var id = m.Teams[t][i];
                m.RoundMax[t * 2 + i] = m.Left.Contains(id) ? 0 : host.Fighter(id).MaxHealth;
            }
        }

        m.State = MatchState.Round;
        m.Fought = true;
        m.StateSince = now;
        host.Announce(m, true);
    }

    private void Round(Match m, TimeSpan now, TimeSpan inState)
    {
        // both are asked in this tick: both teams dead at once is a round for nobody
        var (a, b) = (Alive(m, 0), Alive(m, 1));
        int winner;
        if (!a || !b) winner = a ? 0 : b ? 1 : -1;
        else if (inState >= _s.Round)
        {
            var (pa, pb) = (Percent(m, 0), Percent(m, 1));
            winner = pa > pb ? 0 : pb > pa ? 1 : -1;
        }
        else return;

        if (winner >= 0) m.AddWin(winner);
        host.RoundEnded(m, winner);
        if (Math.Max(m.Wins[0], m.Wins[1]) >= _s.RoundsToWin || m.Round >= _s.MaxRounds) Finish(m, now); // takes the opponents back
        else
        {
            host.Announce(m, false);
            BeginCountdown(m, now);
        }
    }

    private bool Alive(Match m, int team)
    {
        for (var i = 0; i < m.Teams[team].Count; i++)
        {
            var id = m.Teams[team][i];
            if (!m.Left.Contains(id) && host.Fighter(id) is { Present: true, Standing: true }) return true;
        }

        return false;
    }

    /// <summary>
    /// The life of the team in percent of its maximum, both players added. The maximum is each one's at the start of the round and it stays when he
    /// leaves (who left has no life): a dead partner who leaves does not raise the percent of his team
    /// </summary>
    private double Percent(Match m, int team)
    {
        long health = 0, max = 0;
        for (var i = 0; i < m.Teams[team].Count; i++)
        {
            max += m.RoundMax[team * 2 + i];
            if (m.Left.Contains(m.Teams[team][i])) continue;
            if (host.Fighter(m.Teams[team][i]) is { Present: true, Standing: true } f) health += f.Health;
        }

        return max > 0 ? (double)health / max : 0;
    }

    /// <summary>The character is out for good: lost, and his place goes. A failing release is tried again at the close</summary>
    private void Out(Match m, uint id)
    {
        if (!m.Left.Add(id)) return;
        registry.Remove(m, id);
        Free(m, id);
    }

    private void Free(Match m, uint id)
    {
        if (m.Released.Contains(id)) return;
        try
        {
            host.Release(m, id);
            m.Released.Add(id); // only when it worked
        }
#pragma warning disable CA1031 // the match goes on, and the close tries again
        catch (Exception e)
        {
            logger?.LogError(e, "Match {Number}: {Character} could not be released; the close tries again", m.Number, id);
        }
#pragma warning restore CA1031
    }

    /// <summary>A team with nobody left has lost. True if the match ended there</summary>
    private bool Check(Match m, TimeSpan now)
    {
        if (m.State is MatchState.Ended or MatchState.Closed) return false; // nothing more to decide
        var (e0, e1) = (Empty(m, 0), Empty(m, 1));
        if (!e0 && !e1) return false;
        Finish(m, now, e0 ? (e1 ? -1 : 1) : 0);
        return true;
    }

    private static bool Empty(Match m, int team)
    {
        for (var i = 0; i < m.Teams[team].Count; i++)
        {
            if (!m.Left.Contains(m.Teams[team][i])) return false;
        }

        return true;
    }

    /// <summary>The result is known: it goes out once, now, and the match waits its last seconds</summary>
    private void Finish(Match m, TimeSpan now, int? byDeparture = null)
    {
        if (m.State is MatchState.Ended or MatchState.Closed) return;
        if (m.State == MatchState.Round) host.Announce(m, false);
        m.State = MatchState.Ended;
        m.StateSince = now;
        m.Winner = byDeparture ?? (m.Wins[0] == m.Wins[1] ? -1 : m.Wins[0] > m.Wins[1] ? 0 : 1);
        SendResult(m, aborted: false);
    }

    private void SendResult(Match m, bool aborted)
    {
        if (m.ResultSent) return;
        m.ResultSent = true;
        host.Ended(new MatchResult(m.Number, m.Teams, aborted ? -1 : m.Winner, m.Round, [.. m.Wins], [.. m.Left], aborted, m.Fought, m.Names));
    }

    /// <summary>The one end: whatever the way out, the result goes out if it did not, everybody is freed and the match is gone</summary>
    private void Close(Match m, bool aborted)
    {
        if (m.State == MatchState.Closed) return;
        var wasRound = m.State == MatchState.Round;
        m.State = MatchState.Closed;
        _matches.Remove(m);
        try
        {
            if (wasRound) Try(() => host.Announce(m, false), m);
            Try(() => SendResult(m, aborted), m);
        }
        finally
        {
            for (var pass = 0; pass < 2; pass++) // a release that failed is tried once more
            {
                for (var t = 0; t < 2; t++)
                {
                    for (var i = 0; i < m.Teams[t].Count; i++)
                    {
                        m.Left.Add(m.Teams[t][i]);
                        Free(m, m.Teams[t][i]);
                    }
                }
            }

            Try(() => host.Closed(m), m);
            registry.Remove(m);
        }
    }

    // one host call that fails must not keep the others from running: the match has to be freed
    private void Try(Action action, Match m)
    {
        try
        {
            action();
        }
#pragma warning disable CA1031 // the end of a match always runs to its last line
        catch (Exception e)
        {
            logger?.LogError(e, "Match {Number}: a call of the host failed at the close", m.Number);
        }
#pragma warning restore CA1031
    }
}
