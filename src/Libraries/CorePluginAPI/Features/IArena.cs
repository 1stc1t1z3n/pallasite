using Pallasite.API.Game.World;

namespace Pallasite.API.Features;

/// <summary>
/// Where the matches are: the map (a copy of it is made for each match) and the start points of each team, in cells from the corner of the
/// map (as the dungeons' entries). One point for each member of a team, in the order of the team; the first is used for a team of one
/// </summary>
public sealed record ArenaSite(string Map, IReadOnlyList<(int X, int Y)> TeamA, IReadOnlyList<(int X, int Y)> TeamB);

/// <summary>How a start of a match went: who stopped it and why, or that it started</summary>
/// <param name="Started">True: the match exists and the players are in it</param>
/// <param name="PlayerId">Who cannot, or 0 when it is the match itself that cannot start now (no free copy, the feature of the arena has no map)</param>
/// <param name="Why">What the player reads, or what the log says</param>
/// <param name="Number">The number of the match that started, the one <see cref="MatchEnded"/> carries (0 when it did not start)</param>
public readonly record struct MatchStartResult(bool Started, uint PlayerId = 0, Text? Why = null, int Number = 0);

/// <summary>What a feature asks of the core to make and end a match. In one step of the tick, no await</summary>
public interface IArenaMatches
{
    /// <summary>
    /// "May this player be put in a match now, and if not, why?": the core's one list (dead, in a match, a trade or shop or dialog open, in a duel,
    /// a hit in the last seconds, in a place in another copy, in a running guild war). It answers for the arena only
    /// </summary>
    /// <returns>null: he may; or what he reads instead. <see cref="Text.None"/>: he is not there to read it</returns>
    Text? WhyNot(IPlayerEntity player);

    /// <summary>The matches that run now, of all the features: the limit of the queue is checked against it</summary>
    int Running { get; }

    /// <summary>Makes the match of two teams (one or two characters each) in one step, or changes nothing and says who cannot and why. <paramref name="roundSeconds"/> is 10 to 600</summary>
    MatchStartResult TryStart(IReadOnlyList<uint> teamA, IReadOnlyList<uint> teamB, int roundSeconds, ArenaSite? site);

    /// <summary>Where the match of this character is, for the notices of the arena (null: he is in none)</summary>
    ArenaMatchView? ViewOf(uint playerId) => null;

    /// <summary>A character leaves his match for good (<c>/arena leave</c>): it counts as lost for him. False, and nothing happens, if he is in none</summary>
    bool Leave(uint playerId);
}

/// <summary>The match a character is in: the round now (1 to <paramref name="Rounds"/>), the rounds won by his team and by the other, how many rounds there are at most, and whether it is over</summary>
public readonly record struct ArenaMatchView(int Round, int OwnWins, int OtherWins, int Rounds, bool Over);

/// <summary>
/// Fact: a match ended, once, on the tick where the result is known (it does not wait for the copy to close). <paramref name="Winner"/> is
/// the team (0 or 1), or -1 for nobody; <paramref name="Aborted"/> is a match that was closed (the server stopped, a failure) and counts for nothing;
/// <paramref name="Fought"/> is false when it ended before the first round began (somebody left, or did not come)
/// </summary>
public readonly record struct MatchEnded(int Number, IReadOnlyList<IReadOnlyList<uint>> Teams, int Winner, int Rounds, IReadOnlyList<int> Wins,
    IReadOnlyList<uint> Left, bool Aborted, bool Fought = true);
