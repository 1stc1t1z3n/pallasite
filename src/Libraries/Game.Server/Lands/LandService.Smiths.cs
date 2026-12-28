using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.World;
using Pallasite.Game.Extensions;
using Pallasite.Game.Persistence.Entities.Guilds;
using Pallasite.Game.PlayerUtils;
using Pallasite.Game.Services;
using Pallasite.Game.World;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.Lands;

// The smiths a guild's buildings bring: a building of buildings.json with an npc has him standing at the front of it while the
// building stands and the plot is that guild's. Kept apart from the buildings: it only follows what is read of them
internal sealed partial class LandService
{
    private const string SmithKind = "smith-";

    private sealed record Standing(MonsterEntity Npc, uint Plot, uint Guild, string Kind, uint Number);

    private const int Square = 50; // the side of the squares of the walls of buildings and of the map's attributes
    private const byte Unseen = 0, Closed = 1, Reached = 2;

    private readonly Dictionary<uint, Standing> _smiths = []; // by the building's row

    /// <summary>The plots whose buildings, walls or owner changed since the smiths were placed: only they are walked again</summary>
    private readonly HashSet<uint> _changed = [];

    /// <summary>The squares of each walked plot that the map itself closes: read once, the map's ground never changes</summary>
    private readonly Dictionary<uint, byte[]> _ground = [];

    // one walk at a time, on the tick: the squares of the last plot walked and the ring round it, kept between walks
    private byte[] _squares = [];
    private int[] _walk = [];
    private (int Left, int Top, int Width, int Height) _walked;

    /// <summary>Walks of a plot made to place smiths</summary>
    internal int SmithWalks { get; private set; }

    private void ValidateSmiths(IMonsterManager monsters)
    {
        foreach (var building in _catalogue.Values)
        {
            if (building.Npc != 0 && monsters.GetMonster(building.Npc) is not { Type: EEntityType.NPC })
                throw new FatalLoadException($"{BuildingsName}: building {building.Number}: {building.Npc} is no NPC of mob_proto");
        }
    }

    /// <summary>The building of the row is still there with that number (an alchemist's ore changes it), on a plot of the guild</summary>
    private bool Stands(uint row, uint guild, uint number) =>
        _rows.TryGetValue(row, out var building) && building.Number == number && _owners.TryGetValue(building.PlotId, out var owner) && owner.Guild == guild;

    /// <summary>
    /// Walks the plot in from the ring round it, side by side only (a corner of two walls lets nobody through): what it reaches, a customer can
    /// </summary>
    private void Walk(Map map, Plot plot)
    {
        SmithWalks++;
        var (left, top) = (((int)map.Position.X + plot.X * 100) / Square - 1, ((int)map.Position.Y + plot.Y * 100) / Square - 1);
        var (width, height) = (plot.Width * 100 / Square + 2, plot.Height * 100 / Square + 2);
        _walked = (left, top, width, height);
        var count = width * height;
        if (_squares.Length < count) (_squares, _walk) = (new byte[count], new int[count]);
        if (!_ground.TryGetValue(plot.Id, out var ground)) _ground[plot.Id] = ground = MapGround(map);
        ground.CopyTo(_squares, 0);
        CloseWalls(map, plot);

        var queued = 0;
        for (var x = 0; x < width; x++)
        {
            Visit(x);
            Visit(count - width + x);
        }

        for (var y = 1; y < height - 1; y++)
        {
            Visit(y * width);
            Visit(y * width + width - 1);
        }

        for (var taken = 0; taken < queued; taken++)
        {
            var at = _walk[taken];
            var x = at % width;
            if (x > 0) Visit(at - 1);
            if (x < width - 1) Visit(at + 1);
            if (at >= width) Visit(at - width);
            if (at < count - width) Visit(at + width);
        }

        void Visit(int at)
        {
            if (_squares[at] != Unseen) return;
            _squares[at] = Reached;
            _walk[queued++] = at;
        }
    }

    private (int X, int Y) Middle(int x, int y) => ((_walked.Left + x) * Square + Square / 2, (_walked.Top + y) * Square + Square / 2);

    private byte[] MapGround(Map map)
    {
        var (_, _, width, height) = _walked;
        var ground = new byte[width * height];
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var (px, py) = Middle(x, y);
                if (!map.IsPositionInside(px, py) || map.IsMapAttr(new Coordinates((uint)px, (uint)py), EMapAttributes.BLOCK | EMapAttributes.OBJECT))
                    ground[y * width + x] = Closed;
            }
        }

        return ground;
    }

    /// <summary>The walls of the buildings of this plot and of those that touch it: only the squares under each building are asked</summary>
    private void CloseWalls(Map map, Plot plot)
    {
        var (left, top, width, height) = _walked;
        foreach (var row in _rows.Values)
        {
            if (_catalogue[row.Number].Walls is not { Count: > 0 } || !Touch(_plots[row.PlotId], plot)) continue;
            var corners = Ground(map, row).Corners();
            var (fromX, toX) = ((int)corners.Min(c => c.X) / Square - left, (int)corners.Max(c => c.X) / Square - left);
            var (fromY, toY) = ((int)corners.Min(c => c.Y) / Square - top, (int)corners.Max(c => c.Y) / Square - top);
            for (var y = Math.Max(0, fromY); y <= Math.Min(height - 1, toY); y++)
            {
                for (var x = Math.Max(0, fromX); x <= Math.Min(width - 1, toX); x++)
                {
                    var (px, py) = Middle(x, y);
                    if (map.InWall(px, py)) _squares[y * width + x] = Closed;
                }
            }
        }
    }

    /// <summary>
    /// After <see cref="Walk"/> of its plot: the middle of the front of the building; with that ground closed (a wall, the map), or shut off from
    /// the outside of the plot, the nearest ground of the plot that was reached. Null when there is none
    /// </summary>
    private (int X, int Y)? SmithSpot(Map map, (int X, int Y) front)
    {
        var (left, top, width, height) = _walked;
        var (atX, atY) = (front.X / Square - left, front.Y / Square - top);
        if (atX >= 0 && atX < width && atY >= 0 && atY < height && _squares[atY * width + atX] == Reached &&
            ((IMovementTerrain)map).IsWalkable(front.X, front.Y)) return front;

        (int X, int Y)? nearest = null;
        var best = long.MaxValue;
        for (var y = 1; y < height - 1; y++) // the ring is not the plot
        {
            for (var x = 1; x < width - 1; x++)
            {
                if (_squares[y * width + x] != Reached) continue;
                var (px, py) = Middle(x, y);
                var far = (long)(px - front.X) * (px - front.X) + (long)(py - front.Y) * (py - front.Y);
                if (far < best) (best, nearest) = (far, (px, py));
            }
        }

        return nearest;
    }

    /// <summary>The two plots share some ground or nearly: a wall of one can close the ring of the other</summary>
    private static bool Touch(Plot a, Plot b) =>
        a.Map == b.Map && a.X <= b.X + b.Width + 1 && b.X <= a.X + a.Width + 1 && a.Y <= b.Y + b.Height + 1 && b.Y <= a.Y + a.Height + 1;

    /// <summary>
    /// After what stands and who owns was read: smiths go when their building or its owner did. Where something changed, the plot is walked once
    /// and its smiths appear, or move off ground that was closed round them
    /// </summary>
    private void SyncSmiths()
    {
        foreach (var (row, smith) in _smiths.Where(x => !Stands(x.Key, x.Value.Guild, x.Value.Number)).ToList())
        {
            _smiths.Remove(row);
            RealMap(_plots[smith.Plot].Map!)?.DespawnEntity(smith.Npc);
        }

        if (_changed.Count == 0) return;
        foreach (var plot in _rows.Values.Where(x => _catalogue[x.Number].Npc != 0).GroupBy(x => _plots[x.PlotId]))
        {
            if (!_changed.Any(x => Touch(_plots[x], plot.Key)) || !_owners.TryGetValue(plot.Key.Id, out var owner) ||
                RealMap(plot.Key.Map!) is not { } map) continue;
            Walk(map, plot.Key);
            foreach (var row in plot) Stand(map, row, owner.Guild);
        }

        _changed.Clear();
    }

    private void Stand(Map map, GuildBuilding row, uint guild)
    {
        var building = _catalogue[row.Number];
        var corners = Ground(map, row).Corners(); // the third and fourth are the front's
        var front = ((int)Math.Round((corners[2].X + corners[3].X) / 2), (int)Math.Round((corners[2].Y + corners[3].Y) / 2));
        var spot = SmithSpot(map, front);
        if (_smiths.TryGetValue(row.Id, out var there))
        {
            if (spot == (there.Npc.PositionX, there.Npc.PositionY)) return;
            _smiths.Remove(row.Id);
            map.DespawnEntity(there.Npc);
        }

        if (spot is not var (x, y))
        {
            logger.LogWarning("Guild land: no open ground on plot {PlotId} for the smith of building {Id}", row.PlotId, row.Id);
            return;
        }

        var npc = new MonsterEntity(services.GetRequiredService<IMonsterManager>(), services.GetRequiredService<IDropProvider>(),
            services.GetRequiredService<IAnimationManager>(), services, map, logger, building.Npc, x, y);
        map.SpawnEntity(npc);
        _smiths[row.Id] = new Standing(npc, row.PlotId, guild, building.Kind!, row.Number);
    }

    /// <summary>The kingdom of the plot's map (Game:Pvp:HomeMaps) is not his; on a map of none, nobody is from abroad</summary>
    private bool Abroad(PlayerEntity customer, uint plot) =>
        services.GetRequiredService<IOptions<GameOptions>>().Value.Pvp.HomeMaps.TryGetValue(_plots[plot].Map!, out var home) && home != customer.Empire;

    /// <summary>The guild's smith this NPC is, on the terms of this customer; null when it is none</summary>
    internal ISmithTerms? SmithAt(PlayerEntity customer, IEntity npc)
    {
        foreach (var (row, smith) in _smiths)
        {
            if (!ReferenceEquals(smith.Npc, npc) || !smith.Kind.StartsWith(SmithKind, StringComparison.Ordinal)) continue;
            var options = services.GetRequiredService<IOptions<GameOptions>>().Value;
            return new GuildSmith(customer, npc, smith.Kind[SmithKind.Length..], smith.Guild, () => Stands(row, smith.Guild, smith.Number) && _smiths.TryGetValue(row, out var now) && ReferenceEquals(now.Npc, npc), Abroad(customer, smith.Plot),
                options.Guild.MaxMoney, (time ?? TimeProvider.System).GetUtcNow().UtcDateTime);
        }

        return null;
    }
}
