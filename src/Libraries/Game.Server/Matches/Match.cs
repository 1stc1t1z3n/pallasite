using System.Collections.Concurrent;
using Pallasite.API.Game.World;

namespace Pallasite.Game.Matches;

/// <summary>Where a match is (docs/design/combat/arenas.md, section 2). Only <see cref="Round"/> lets the opponents hit</summary>
public enum MatchState { Waiting, Countdown, Round, Ended, Closed }

/// <summary>A match: two teams of characters and where it is. The teams are by character, not by party, and are copied: nobody changes them later</summary>
public sealed class Match
{
    public Match(int number, IEnumerable<uint> teamA, IEnumerable<uint> teamB)
    {
        ArgumentNullException.ThrowIfNull(teamA);
        ArgumentNullException.ThrowIfNull(teamB);
        Number = number;
        Teams = [[.. teamA.Distinct()], [.. teamB.Distinct()]];
        if (Teams[0].Count is 0 or > 2 || Teams[1].Count is 0 or > 2) throw new ArgumentException("A team has one or two characters");
        if (Teams[0].Intersect(Teams[1]).Any()) throw new ArgumentException("A character cannot be in both teams");
    }

    public int Number { get; }

    /// <summary>Only the manager of the matches (or a test) moves it</summary>
    public MatchState State { get; internal set; } = MatchState.Waiting;

    /// <summary>The characters of each team</summary>
    public IReadOnlyList<IReadOnlyList<uint>> Teams { get; }

    /// <summary>0 or 1, or -1 for a character that is not in this match</summary>
    public int TeamOf(uint characterId) => Teams[0].Contains(characterId) ? 0 : Teams[1].Contains(characterId) ? 1 : -1;

    /// <summary>Round 1 to 3 (0 before the first)</summary>
    public int Round { get; internal set; }

    /// <summary>Rounds won by each team</summary>
    public IReadOnlyList<int> Wins => _wins;
    private readonly int[] _wins = new int[2];
    internal void AddWin(int team) => _wins[team]++;

    /// <summary>The copy of the map this match is played in, and the start point of each character (by team and place in it)</summary>
    internal World.Map? Copy { get; set; }

    internal Dictionary<uint, (int X, int Y)> Starts { get; } = [];

    /// <summary>The names of the fighters when the match began (one who left the game cannot be asked), for the texts of the rounds</summary>
    internal Dictionary<uint, string> Names { get; } = [];

    // who has come to the copy, and who is out for good (tick thread only)
    internal HashSet<uint> Arrived { get; } = [];
    internal HashSet<uint> Left { get; } = [];

    /// <summary>A round began (the fighters could hit): a match that ends before it moves no points</summary>
    internal bool Fought { get; set; }
    internal HashSet<uint> Released { get; } = []; // the host freed him (a failing Release is tried again at the close)
    internal long[] RoundMax { get; } = new long[4]; // the maximum life of each member when the round began, [team * 2 + index]: who leaves keeps his
    internal TimeSpan Created, StateSince;
    internal bool ResultSent;
    internal int LastCount, Winner = -1;

}

/// <summary>The one question the rest of the core asks about matches: which one is this character in, if any</summary>
public interface IMatches
{
    Match? Of(uint characterId);

    /// <summary>Somebody is in a match: without one, a check of a hit asks nothing more of the matches</summary>
    bool Any { get; }
}

/// <summary>The matches that run, by character. Read by any thread that asks a hit; changed only by the manager, on the tick</summary>
public sealed class MatchRegistry : IMatches
{
    private readonly ConcurrentDictionary<uint, Match> _byCharacter = new();
    private int _characters; // of _byCharacter, kept beside it: its own count takes every lock of the dictionary

    public Match? Of(uint characterId) => _byCharacter.GetValueOrDefault(characterId);

    public bool Any => Volatile.Read(ref _characters) > 0;

    /// <summary>False, and nothing changes, when a character of the match is in another already</summary>
    internal bool Add(Match match)
    {
        ArgumentNullException.ThrowIfNull(match);
        var all = match.Teams.SelectMany(t => t).ToList();
        if (all.Any(id => _byCharacter.ContainsKey(id))) return false;
        foreach (var id in all)
        {
            if (_byCharacter.TryAdd(id, match)) Interlocked.Increment(ref _characters);
        }

        return true;
    }

    internal void Remove(Match match)
    {
        ArgumentNullException.ThrowIfNull(match);
        foreach (var id in match.Teams.SelectMany(t => t)) Remove(match, id);
    }

    internal void Remove(Match match, uint characterId)
    {
        if (_byCharacter.TryRemove(new KeyValuePair<uint, Match>(characterId, match))) Interlocked.Decrement(ref _characters);
    }
}

/// <summary>Who may hit whom, and who may help whom, in a match (section 3). The answer is final: no kingdom, party, guild or war counts</summary>
internal static class MatchRules
{
    /// <summary>Null: neither is in a match, the other rules ask. Else yes only for opposite teams of one match, in a round, both standing</summary>
    public static bool? MayHit(IMatches? matches, IPlayerEntity attacker, IPlayerEntity victim)
    {
        if (matches is not { Any: true }) return null;
        var (a, v) = (matches.Of(attacker.Player.Id), matches.Of(victim.Player.Id));
        if (a is null && v is null) return null;
        if (a is null || !ReferenceEquals(a, v)) return false;
        return a.State == MatchState.Round && a.TeamOf(attacker.Player.Id) != a.TeamOf(victim.Player.Id) && !attacker.Dead && !victim.Dead;
    }

    /// <summary>Null: neither is in a match. Else whether they are in the same team of the same one</summary>
    public static bool? Teammates(IMatches? matches, IPlayerEntity a, IPlayerEntity b)
    {
        if (matches is not { Any: true }) return null;
        var (ma, mb) = (matches.Of(a.Player.Id), matches.Of(b.Player.Id));
        if (ma is null && mb is null) return null;
        return ma is not null && ReferenceEquals(ma, mb) && ma.TeamOf(a.Player.Id) == ma.TeamOf(b.Player.Id);
    }

    /// <summary>
    /// The client only lets a player hit one of his kingdom in a duel: each opponent is announced with the packet of the duel when a round
    /// begins (<paramref name="on"/>), and taken back at its end (or put back as the duel of their own that they had: <paramref name="duelOf"/>).
    /// Only to the players inside. Not through the duels of the manager: no revenge and no expiry come of a match
    /// </summary>
    public static void AnnounceOpponents(Match match, IWorld world, bool on, Func<uint, uint, bool>? duelOf = null)
    {
        ArgumentNullException.ThrowIfNull(match);
        ArgumentNullException.ThrowIfNull(world);
        foreach (var idA in match.Teams[0])
        {
            foreach (var idB in match.Teams[1])
            {
                if (world.GetPlayerByPid(idA) is not { } a || world.GetPlayerByPid(idB) is not { } b) continue;
                var packet = new Pallasite.API.Packets.Pvp { VidSrc = a.Vid, VidDst = b.Vid, Mode = on || duelOf?.Invoke(idA, idB) == true ? PvpManager.MODE_FIGHT : PvpManager.MODE_NONE }; // a duel of their own from before comes out right
                a.Connection.Send(packet);
                b.Connection.Send(packet);
            }
        }
    }
}
