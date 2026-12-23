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
internal sealed class ArenaService(IWorld world, MatchManager matches) : IArenaMatches
{
    public Text? WhyNot(IPlayerEntity player)
    {
        ArgumentNullException.ThrowIfNull(player);
        if (player is not PlayerEntity p) return Text.None;
        if (p.WhyNot(Activity.Arena) is { } why) return why.Text ?? Text.None;
        // a place in another copy (a dungeon, a match): the places are the world's
        return world is Pallasite.Game.World.World w && w.PlaceOf(p.Player.Id) is not null ? Texts.Refusal.Copy : null;
    }

    public int Running => matches.Count;

    public MatchStartResult TryStart(IReadOnlyList<uint> teamA, IReadOnlyList<uint> teamB, int roundSeconds)
    {
        ArgumentNullException.ThrowIfNull(teamA);
        ArgumentNullException.ThrowIfNull(teamB);
        if (teamA.Count is < 1 or > 2 || teamA.Count != teamB.Count || teamA.Intersect(teamB).Any()) throw new ArgumentException("Two teams of one or two, of different characters");
        ArgumentOutOfRangeException.ThrowIfLessThan(roundSeconds, 10);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(roundSeconds, 600);
        foreach (var id in teamA.Concat(teamB))
        {
            if (world.GetPlayerByPid(id) is not { } player) return new MatchStartResult(false, id, Text.None);
            if (WhyNot(player) is { } why) return new MatchStartResult(false, id, why);
        }

        return new MatchStartResult(false, 0, Texts.Match.NoCopy); // ponytail: the copy of the map and the warps (DG-03) make the match here
    }

    public void Leave(uint playerId) => matches.Leave(playerId, matches.Now);
}
