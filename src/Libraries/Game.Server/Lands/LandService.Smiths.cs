using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.World;
using Pallasite.Game.Extensions;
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

    private sealed record Standing(MonsterEntity Npc, uint Plot, uint Guild, string Kind);

    private readonly Dictionary<uint, Standing> _smiths = []; // by the building's row

    private void ValidateSmiths(IMonsterManager monsters)
    {
        foreach (var building in _catalogue.Values)
        {
            if (building.Npc != 0 && monsters.GetMonster(building.Npc) is not { Type: EEntityType.NPC })
                throw new FatalLoadException($"{BuildingsName}: building {building.Number}: {building.Npc} is no NPC of mob_proto");
        }
    }

    /// <summary>The building of the row is still there, on a plot of the guild</summary>
    private bool Stands(uint row, uint guild) =>
        _rows.TryGetValue(row, out var building) && _owners.TryGetValue(building.PlotId, out var owner) && owner.Guild == guild;

    /// <summary>
    /// The middle of the front of the building; with that ground closed (a wall, the map), or shut off from the outside of the plot, the nearest
    /// ground of the plot a customer can walk to. Null when there is none
    /// </summary>
    private static (int X, int Y)? SmithSpot(Map map, Plot plot, (int X, int Y) front)
    {
        // ponytail: the whole plot is walked for each smith at each read of the plots (rare: a building, a sale, a loss); keep it by plot if it shows
        const int cell = 50; // the squares of the walls of buildings
        IMovementTerrain terrain = map;
        var (left, top) = (((int)map.Position.X + plot.X * 100) / cell, ((int)map.Position.Y + plot.Y * 100) / cell);
        var (right, bottom) = (left + plot.Width * 100 / cell, top + plot.Height * 100 / cell); // the first squares outside
        var reached = new HashSet<(int X, int Y)>();
        var next = new Queue<(int X, int Y)>();
        // walked in from the ring round the plot, side by side only: a corner of two walls lets nobody through
        for (var x = left - 1; x <= right; x++)
        {
            Visit(x, top - 1);
            Visit(x, bottom);
        }

        for (var y = top; y < bottom; y++)
        {
            Visit(left - 1, y);
            Visit(right, y);
        }

        while (next.TryDequeue(out var at))
        {
            Visit(at.X + 1, at.Y);
            Visit(at.X - 1, at.Y);
            Visit(at.X, at.Y + 1);
            Visit(at.X, at.Y - 1);
        }

        if (reached.Contains((front.X / cell, front.Y / cell)) && terrain.IsWalkable(front.X, front.Y)) return front;
        return reached.Where(c => c.X >= left && c.X < right && c.Y >= top && c.Y < bottom)
            .Select(c => ((int X, int Y)?)(c.X * cell + cell / 2, c.Y * cell + cell / 2))
            .MinBy(p => Math.Pow(p!.Value.X - front.X, 2) + Math.Pow(p.Value.Y - front.Y, 2));

        void Visit(int x, int y)
        {
            if (x < left - 1 || x > right || y < top - 1 || y > bottom || !terrain.IsWalkable(x * cell + cell / 2, y * cell + cell / 2)) return;
            if (reached.Add((x, y))) next.Enqueue((x, y));
        }
    }

    /// <summary>After what stands and who owns was read: smiths go, appear and move off ground that was closed round them</summary>
    private void SyncSmiths()
    {
        foreach (var (row, smith) in _smiths.Where(x => !Stands(x.Key, x.Value.Guild)).ToList())
        {
            _smiths.Remove(row);
            RealMap(_plots[smith.Plot].Map!)?.DespawnEntity(smith.Npc);
        }

        foreach (var row in _rows.Values)
        {
            var building = _catalogue[row.Number];
            if (building.Npc == 0 || !_owners.TryGetValue(row.PlotId, out var owner) || RealMap(_plots[row.PlotId].Map!) is not { } map) continue;
            var corners = Ground(map, row).Corners(); // the third and fourth are the front's
            var front = ((int)Math.Round((corners[2].X + corners[3].X) / 2), (int)Math.Round((corners[2].Y + corners[3].Y) / 2));
            var spot = SmithSpot(map, _plots[row.PlotId], front);
            if (_smiths.TryGetValue(row.Id, out var there))
            {
                if (spot == (there.Npc.PositionX, there.Npc.PositionY)) continue;
                _smiths.Remove(row.Id);
                map.DespawnEntity(there.Npc);
            }

            if (spot is not var (x, y))
            {
                logger.LogWarning("Guild land: no open ground on plot {PlotId} for the smith of building {Id}", row.PlotId, row.Id);
                continue;
            }

            var npc = new MonsterEntity(services.GetRequiredService<IMonsterManager>(), services.GetRequiredService<IDropProvider>(),
                services.GetRequiredService<IAnimationManager>(), services, map, logger, building.Npc, x, y);
            map.SpawnEntity(npc);
            _smiths[row.Id] = new Standing(npc, row.PlotId, owner.Guild, building.Kind![SmithKind.Length..]);
        }
    }

    /// <summary>The guild's smith this NPC is, on the terms of this customer; null when it is none</summary>
    internal ISmithTerms? SmithAt(PlayerEntity customer, IEntity npc)
    {
        foreach (var (row, smith) in _smiths)
        {
            if (!ReferenceEquals(smith.Npc, npc)) continue;
            var options = services.GetRequiredService<IOptions<GameOptions>>().Value;
            var map = _plots[smith.Plot].Map!;
            // the kingdom of the map (Game:Pvp:HomeMaps); on a map of none, nobody is from abroad
            var abroad = options.Pvp.HomeMaps.TryGetValue(map, out var home) && home != customer.Empire;
            return new GuildSmith(customer, npc, smith.Kind, smith.Guild, () => Stands(row, smith.Guild) && _smiths.TryGetValue(row, out var now) && ReferenceEquals(now.Npc, npc), abroad,
                options.Guild.MaxMoney, (time ?? TimeProvider.System).GetUtcNow().UtcDateTime);
        }

        return null;
    }
}
