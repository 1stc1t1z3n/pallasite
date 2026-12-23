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
/// Called by the features on the tick: each of the three checks it in Debug (<see cref="SimulationThread.AssertTick"/>).
/// </summary>
internal sealed class ArenaService(IWorld world, MatchManager matches, ILogger<ArenaService>? logger = null, SimulationThread? simulation = null) : IArenaMatches
{
    public Text? WhyNot(IPlayerEntity player)
    {
        simulation?.AssertTick();
        ArgumentNullException.ThrowIfNull(player);
        if (player is not PlayerEntity p) return Text.None;
        if (p.WhyNot(Activity.Arena) is { } why) return why.Text ?? Text.None;
        // a place in another copy (a dungeon, a match): the places are the world's
        return world is Pallasite.Game.World.World w && w.PlaceOf(p.Player.Id) is not null ? Texts.Refusal.Copy : null;
    }

    public int Running => matches.Count;

    public ArenaMatchView? ViewOf(uint playerId)
    {
        if (matches.Of(playerId) is not { } match) return null;
        var team = match.TeamOf(playerId);
        if (team < 0) return null;
        return new ArenaMatchView(Math.Max(1, match.Round), match.Wins[team], match.Wins[1 - team], matches.MaxRounds, match.State >= MatchState.Ended);
    }

    public MatchStartResult TryStart(IReadOnlyList<uint> teamA, IReadOnlyList<uint> teamB, int roundSeconds, ArenaSite? site)
    {
        simulation?.AssertTick();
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
        if (!SiteIsGood(site, original)) return new MatchStartResult(false, 0, Texts.Match.NoCopy);
        var starts = new List<(int X, int Y)>(4);
        foreach (var (team, points) in new[] { (teamA, site.TeamA), (teamB, site.TeamB) })
        {
            if (points.Count < team.Count) return new MatchStartResult(false, 0, Texts.Match.NoCopy); // a pair needs two points
            for (var i = 0; i < team.Count; i++) starts.Add(Corner(original, points[i]));
        }

        var copy = real.MakeCopy(site.Map, arena: true);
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
            match.Names[id] = player.Name;
            if (real.Enter(id, copy, at, (player.PositionX, player.PositionY)) is not { } place)
            {
                foreach (var done in entered) real.RemovePlace(done);
                copy.Closing = true;
                return new MatchStartResult(false, 0, Texts.Match.NoCopy);
            }

            player.EndForm(); // no form in a ranked fight
            place.Restore = (player.Health, player.Mana); // what he has at the exit, whatever happens in the match
            place.Brought = player.NoteBrought();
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

        return new MatchStartResult(true, Number: match.Number);
    }

    private int _number;
    private ArenaSite? _siteChecked;
    private bool _siteGood;

    /// <summary>
    /// The map and the start points of the site (inside, walkable, outside a safe zone, enough of them for a pair) are looked at once, at the first
    /// start, and not again at each try of the queue. A site that fails is logged once and stays refused until the configuration changes
    /// </summary>
    private bool SiteIsGood(ArenaSite site, Pallasite.Game.World.Map original)
    {
        if (ReferenceEquals(_siteChecked, site)) return _siteGood;
        _siteChecked = site;
        _siteGood = site.TeamA.Count >= 1 && site.TeamB.Count >= 1;
        if (!_siteGood) logger?.LogError("The arena site has no start points");
        foreach (var (x, y) in site.TeamA.Concat(site.TeamB))
        {
            var at = Corner(original, (x, y));
            if (!original.IsPositionInside(at.X, at.Y) || original.IsAttr(new Coordinates((uint)at.X, (uint)at.Y), EMapAttributes.BLOCK | EMapAttributes.OBJECT | EMapAttributes.NON_PVP))
            {
                logger?.LogError("The arena start point {X}|{Y} of map {Map} is outside, on blocked ground or in a safe zone", at.X, at.Y, site.Map);
                _siteGood = false;
            }
        }

        return _siteGood;
    }

    private static (int X, int Y) Corner(Pallasite.Game.World.Map map, (int X, int Y) cell) => ((int)map.Position.X + cell.X * 100, (int)map.Position.Y + cell.Y * 100);

    public bool Leave(uint playerId)
    {
        simulation?.AssertTick();
        return matches.Leave(playerId, matches.Now);
    }
}
