using Microsoft.Extensions.Logging;
using Pallasite.API;
using Pallasite.API.Features;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.World;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.Matches;

/// <summary>
/// What the features ask of the core for the arena (<see cref="IArenaMatches"/>). The check is the one list of
/// <see cref="PlayerEntity.WhyNot"/>. The start checks everybody in one step and changes nothing when one cannot; the copy of the map and the
/// warps join it (DG-03): until then a start that passes the checks says that the arena is not available.
/// </summary>
internal sealed class ArenaService(IWorld world, MatchManager matches, ILogger<ArenaService>? logger = null) : IArenaMatches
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

    public MatchStartResult TryStart(IReadOnlyList<uint> teamA, IReadOnlyList<uint> teamB, int roundSeconds, ArenaSite? site)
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

        if (site is null || world is not Pallasite.Game.World.World real || real.GetMapByName(site.Map) is not Pallasite.Game.World.Map original)
            return new MatchStartResult(false, 0, Texts.Match.NoCopy);
        var starts = new List<(int X, int Y)>(4);
        foreach (var (team, points) in new[] { (teamA, site.TeamA), (teamB, site.TeamB) })
        {
            if (points.Count < team.Count) return new MatchStartResult(false, 0, Texts.Match.NoCopy);
            for (var i = 0; i < team.Count; i++) starts.Add(Corner(original, points[i]));
        }

        // the start has to stop at a point that is not inside, is blocked or is in a safe zone: nobody can hit there
        foreach (var at in starts)
        {
            if (!original.IsPositionInside(at.X, at.Y) || original.IsAttr(new Coordinates((uint)at.X, (uint)at.Y), EMapAttributes.BLOCK | EMapAttributes.OBJECT | EMapAttributes.NON_PVP))
            {
                logger?.LogError("The arena start point {X}|{Y} of map {Map} is outside, on blocked ground or in a safe zone", at.X, at.Y, site.Map);
                return new MatchStartResult(false, 0, Texts.Match.NoCopy);
            }
        }

        var copy = real.MakeCopy(site.Map);
        if (copy is null) return new MatchStartResult(false, 0, Texts.Match.NoCopy);
        copy.IdleLimit = TimeSpan.FromSeconds(10); // closes soon after the last one leaves
        var match = new Match(++_number, teamA, teamB) { Copy = copy };
        var entered = new List<uint>(4);
        var index = 0;
        foreach (var id in teamA.Concat(teamB))
        {
            var player = (PlayerEntity)world.GetPlayerByPid(id)!;
            var at = starts[index++];
            match.Starts[id] = at;
            if (real.Enter(id, copy, at, (player.PositionX, player.PositionY)) is null)
            {
                foreach (var done in entered) real.RemovePlace(done);
                copy.Closing = true;
                return new MatchStartResult(false, 0, Texts.Match.NoCopy);
            }

            entered.Add(id);
        }

        if (!matches.Start(match, matches.Now))
        {
            foreach (var done in entered) real.RemovePlace(done);
            copy.Closing = true;
            return new MatchStartResult(false, 0, Texts.Match.NoCopy);
        }

        foreach (var id in entered)
        {
            var player = (PlayerEntity)world.GetPlayerByPid(id)!;
            player.EnterCopy(match.Starts[id].X, match.Starts[id].Y);
            if (player.WarpTo is null) real.RemovePlace(id); // the warp was refused: his place goes, and Leave is for the match to hear
        }

        return new MatchStartResult(true);
    }

    private int _number;

    private static (int X, int Y) Corner(Pallasite.Game.World.Map map, (int X, int Y) cell) => ((int)map.Position.X + cell.X * 100, (int)map.Position.Y + cell.Y * 100);

    public void Leave(uint playerId) => matches.Leave(playerId, matches.Now);
}
