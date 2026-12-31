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

    public void Announce(Match match, bool on) => MatchRules.AnnounceOpponents(match, World, on, services.GetRequiredService<PvpManager>().IsFight);

    /// <summary>Both sides read who won the round and the standing, and at the end who won the match</summary>
    public void RoundEnded(Match match, int winner)
    {
        var standing = Standing(match.Wins, winner);
        foreach (var id in match.Teams.SelectMany(t => t))
        {
            if (World.GetPlayerByPid(id) is not { } p) continue;
            if (winner < 0) p.SendText(Texts.Match.RoundDrawn, match.Round, standing);
            else p.SendText(Texts.Match.RoundWon, match.Round, NamesOf(match.Teams[winner], match.Names), standing);
        }
    }

    // the score of the team that is named comes first; a draw has nobody to put first
    internal static string Standing(IReadOnlyList<int> wins, int winner) => winner == 1 ? $"{wins[1]}-{wins[0]}" : $"{wins[0]}-{wins[1]}";

    // the names of a team as they were when the match began (who left the game is not found any more)
    private static string NamesOf(IEnumerable<uint> ids, IReadOnlyDictionary<uint, string>? names) =>
        string.Join(" + ", ids.Select(id => names is not null && names.TryGetValue(id, out var n) ? n : "?"));

    private void TellResult(MatchResult result)
    {
        var standing = Standing(result.Wins, result.Winner);
        foreach (var id in result.Teams.SelectMany(t => t))
        {
            if (World.GetPlayerByPid(id) is not { } p) continue;
            if (result.Winner < 0) p.SendText(Texts.Match.MatchDrawn, standing);
            else p.SendText(Texts.Match.MatchWon, NamesOf(result.Teams[result.Winner], result.Names), standing);
        }
    }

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
        if (!result.Aborted) TellResult(result);
        events.MatchEnded.Raise(new(result.Number, result.Teams, result.Winner, result.Rounds, result.Wins, result.Left, result.Aborted, result.Fought));
        logger.LogDebug("Match {Number} ended: winner {Winner}, {Rounds} rounds, wins {A}-{B}", result.Number, result.Winner, result.Rounds,
            result.Wins[0], result.Wins[1]);
    }
}
