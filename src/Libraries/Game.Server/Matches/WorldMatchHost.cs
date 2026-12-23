using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.World;
using Pallasite.Game.Extensions;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.Matches;

/// <summary>
/// What a match asks of the real world. It sees who is in the game and what they have, announces the opponents and counts in the chat.
/// <see cref="PrepareRound"/> and <see cref="Release"/> (stand up, the start points, the exit) need the copy and the places of DG-03: they
/// join with the warp.
/// </summary>
internal sealed class WorldMatchHost(IServiceProvider services, MatchRegistry registry, Features.GameEvents events, ILogger<WorldMatchHost> logger) : IMatchHost
{
    private IWorld World => services.GetRequiredService<IWorld>();

    public MatchFighter Fighter(uint characterId)
    {
        // present = in the copy of his match (a match with no copy, of a test, counts those in the game)
        if (World.GetPlayerByPid(characterId) is not { } p) return default;
        if (registry.Of(characterId)?.Copy is { } copy && p.Map != copy) return default;
        return new MatchFighter(true, !p.Dead, p.Health, p.GetPoint(EPoint.MAX_HP));
    }

    public void PrepareRound(Match match)
    {
        foreach (var id in match.Teams.SelectMany(t => t))
        {
            if (!match.Starts.TryGetValue(id, out var at)) continue;
            if (World.GetPlayerByPid(id) is PlayerEntity { LeftTheGame: false } p && p.Map == match.Copy) p.StandForRound(at.X, at.Y);
        }
    }

    public void Announce(Match match, bool on) => MatchRules.AnnounceOpponents(match, World, on);

    public void Countdown(Match match, int seconds)
    {
        foreach (var id in match.Teams.SelectMany(t => t))
        {
            World.GetPlayerByPid(id)?.SendText(Texts.Match.Countdown, seconds);
        }
    }

    public void Release(Match match, uint characterId)
    {
        if (match.Copy is null) return;
        if (World.GetPlayerByPid(characterId) is PlayerEntity { LeftTheGame: false } p && p.CopyPlace is not null) p.LeaveMatch();
        else (World as World.World)?.RemovePlace(characterId); // not here: its place goes and its row has the exit
    }

    /// <summary>No copy stays open without a match: it closes, and the world sends out whoever is still in it</summary>
    public void Closed(Match match)
    {
        if (match.Copy is { } copy) copy.Closing = true;
    }

    public void Ended(MatchResult result)
    {
        events.MatchEnded.Raise(new(result.Number, result.Teams, result.Winner, result.Rounds, result.Wins, result.Left, result.Aborted, result.Fought));
        logger.LogDebug("Match {Number} ended: winner {Winner}, {Rounds} rounds, wins {A}-{B}", result.Number, result.Winner, result.Rounds,
            result.Wins[0], result.Wins[1]);
    }
}
