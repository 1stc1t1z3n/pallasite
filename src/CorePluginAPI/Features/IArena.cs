using Pallasite.API.Game.World;

namespace Pallasite.API.Features;

/// <summary>"May this player do this now, and if not, why?" for an arena match (docs/design/arenas.md, section 3): the one list of the core</summary>
public interface IPlayerCheck
{
    /// <returns>null: he may; or what he reads instead. <see cref="Text.None"/>: he is not there to read it</returns>
    Text? WhyNot(IPlayerEntity player);
}

/// <summary>How a start of a match went: who stopped it and why, or that it started</summary>
/// <param name="Started">True: the match exists and the players are in it</param>
/// <param name="PlayerId">Who cannot, or 0 when it is the match itself that cannot start now (no free copy, the feature of the arena has no map)</param>
/// <param name="Why">What the player reads, or what the log says</param>
public readonly record struct MatchStartResult(bool Started, uint PlayerId = 0, Text? Why = null);

/// <summary>What a feature asks of the core to make and end a match. In one step of the tick, no await</summary>
public interface IArenaMatches
{
    /// <summary>Makes the match of two teams (one or two characters each) in one step, or changes nothing and says who cannot and why</summary>
    MatchStartResult TryStart(IReadOnlyList<uint> teamA, IReadOnlyList<uint> teamB, int roundSeconds);

    /// <summary>A character leaves his match for good (<c>/arena leave</c>). Nothing happens if he is in none</summary>
    void Leave(uint playerId);
}

/// <summary>
/// Fact: a match ended, once, on the tick where the result is known (it does not wait for the copy to close). <paramref name="Winner"/> is
/// the team (0 or 1), or -1 for nobody; <paramref name="Aborted"/> is a match that was closed (the server stopped, a failure) and counts for nothing
/// </summary>
public readonly record struct MatchEnded(int Number, IReadOnlyList<IReadOnlyList<uint>> Teams, int Winner, int Rounds, IReadOnlyList<int> Wins,
    IReadOnlyList<uint> Left, bool Aborted);
