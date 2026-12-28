using Microsoft.Extensions.DependencyInjection;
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

// The smiths a guild's buildings bring: a building of buildings.json with an npc has him standing at the middle of its front edge while the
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

    /// <summary>After what stands and who owns was read: smiths go and appear accordingly</summary>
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
            if (building.Npc == 0 || _smiths.ContainsKey(row.Id) || !_owners.TryGetValue(row.PlotId, out var owner) ||
                RealMap(_plots[row.PlotId].Map!) is not { } map) continue;
            var corners = Ground(map, row).Corners(); // the third and fourth are the front's
            var npc = new MonsterEntity(services.GetRequiredService<IMonsterManager>(), services.GetRequiredService<IDropProvider>(),
                services.GetRequiredService<IAnimationManager>(), services, map, logger, building.Npc,
                (int)Math.Round((corners[2].X + corners[3].X) / 2), (int)Math.Round((corners[2].Y + corners[3].Y) / 2));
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
            return new GuildSmith(customer, npc, smith.Kind, smith.Guild, () => Stands(row, smith.Guild) && _smiths.ContainsKey(row), abroad,
                options.Guild.MaxMoney, (time ?? TimeProvider.System).GetUtcNow().UtcDateTime);
        }

        return null;
    }
}
