using Pallasite.API;
using Pallasite.API.Features;
using Pallasite.API.Game.World;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.Matches;

/// <summary>
/// What the features ask of the core for the arena (<see cref="IPlayerCheck"/>, <see cref="IArenaMatches"/>). The check is the one list of
/// <see cref="PlayerEntity.WhyNot"/>. The start checks everybody in one step and changes nothing when one cannot; the copy of the map and the
/// warps join it (DG-03): until then a start that passes the checks says that the arena is not available.
/// </summary>
internal sealed class ArenaService(IWorld world, MatchManager matches, MatchRegistry registry) : IPlayerCheck, IArenaMatches
{
    private int _numbers;

    public Text? WhyNot(IPlayerEntity player)
    {
        ArgumentNullException.ThrowIfNull(player);
        if (player is not PlayerEntity p) return Text.None;
        return p.WhyNot(Activity.Arena) is not { } why ? null : why.Text ?? Text.None;
    }

    public MatchStartResult TryStart(IReadOnlyList<uint> teamA, IReadOnlyList<uint> teamB, int roundSeconds)
    {
        ArgumentNullException.ThrowIfNull(teamA);
        ArgumentNullException.ThrowIfNull(teamB);
        if (teamA.Count is < 1 or > 2 || teamA.Count != teamB.Count || teamA.Intersect(teamB).Any()) throw new ArgumentException("Two teams of one or two, of different characters");
        ArgumentOutOfRangeException.ThrowIfLessThan(roundSeconds, 10);
        foreach (var id in teamA.Concat(teamB))
        {
            if (world.GetPlayerByPid(id) is not { } player) return new MatchStartResult(false, id, Text.None);
            if (WhyNot(player) is { } why) return new MatchStartResult(false, id, why);
        }

        return new MatchStartResult(false, 0, Texts.Match.NoCopy); // ponytail: the copy of the map and the warps (DG-03) make the match here
    }

    public void Leave(uint playerId) => matches.Leave(playerId, matches.Now);
}
