using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.World;
using Pallasite.Game.Extensions;
using Pallasite.Game.Persistence;
using Pallasite.Game.Persistence.Entities.Guilds;
using Pallasite.Game.World;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.Lands;

// The buildings of the plots (buildings.json and GuildBuildings): the rows are read with the owners, the entities and the covered ground
// follow them, and the leader's /build line asks for one more
internal sealed partial class LandService
{
    private const string BuildingsName = "buildings.json";

    /// <summary>Longer than any line the build mode sends</summary>
    private const int LongestLine = 64;

    private static readonly TimeSpan LeaderPace = TimeSpan.FromSeconds(1);

    private Dictionary<uint, Building> _catalogue = [];
    private readonly Dictionary<uint, GuildBuilding> _rows = [];
    private readonly Dictionary<uint, BuildingEntity> _built = [];
    private readonly Dictionary<uint, long> _asks = [];

    private async Task LoadCatalogueAsync(CancellationToken token)
    {
        var info = files.GetFileInfo(BuildingsName);
        if (!info.Exists) return;
        if (info.Length > MostBytes) throw new FatalLoadException($"{BuildingsName}: the file is larger than {MostBytes} bytes");
        await using var stream = info.CreateReadStream();
        using var reader = new StreamReader(stream);
        if (!BuildingFile.TryParse(await reader.ReadToEndAsync(token), out var file, out var error)) throw new FatalLoadException($"{BuildingsName}: {error}");
        _catalogue = file.Buildings!.ToDictionary(x => x!.Number, x => x!);
    }

    private void ValidateCatalogue()
    {
        if (_catalogue.Count == 0) return;
        var items = services.GetRequiredService<IItemManager>();
        foreach (var building in _catalogue.Values)
        {
            if (building.Materials?.FirstOrDefault(m => items.GetItem(m!.Item) is null) is { } unknown)
                throw new FatalLoadException($"{BuildingsName}: building {building.Number}: material {unknown.Item} is not an item");
        }
    }

    private async Task<List<GuildBuilding>> ReadBuildingsAsync(CancellationToken token)
    {
        using var scope = scopes.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<GameDbContext>().GuildBuildings.AsNoTracking().ToListAsync(token);
    }

    private bool Known(GuildBuilding row) => _plots.ContainsKey(row.PlotId) && _catalogue.ContainsKey(row.Number);

    /// <summary>What the database has now: what is new appears, what is gone goes</summary>
    private void Apply(List<GuildBuilding> rows)
    {
        var now = rows.Where(Known).ToDictionary(x => x.Id);
        foreach (var gone in _rows.Keys.Where(id => !now.ContainsKey(id)).ToList()) Remove(gone);
        foreach (var row in now.Values)
        {
            if (_rows.TryAdd(row.Id, row)) Place(row);
        }
    }

    private Footprint Ground(Map map, GuildBuilding row) =>
        new((int)map.Position.X + row.X, (int)map.Position.Y + row.Y, _catalogue[row.Number].Ground!, row.Turn);

    /// <summary>Before the first monsters of a map: the ground its buildings cover, as read at the load</summary>
    internal void Cover(Map map)
    {
        foreach (var row in _rows.Values)
        {
            if (_plots[row.PlotId].Map == map.Name) map.Built[row.Id] = Ground(map, row);
        }
    }

    private void Place(GuildBuilding row)
    {
        if (_built.ContainsKey(row.Id) || RealMap(_plots[row.PlotId].Map!) is not { } map) return;
        var ground = Ground(map, row);
        var building = _catalogue[row.Number];
        var entity = new BuildingEntity(services.GetRequiredService<IAnimationManager>(), _world!.GenerateVid(), row.Number, building.TurnX, building.TurnY)
        {
            PositionX = ground.X, PositionY = ground.Y, Rotation = row.Turn
        };
        map.Built[row.Id] = ground;
        map.SpawnEntity(entity);
        _built[row.Id] = entity;
    }

    private void Remove(uint id)
    {
        if (!_rows.Remove(id, out var row) || RealMap(_plots[row.PlotId].Map!) is not { } map) return;
        map.Built.Remove(id);
        if (_built.Remove(id, out var entity)) map.DespawnEntity(entity);
    }

    private readonly record struct Ask(uint Number, int X, int Y, int TurnX, int TurnY, int Turn);

    /// <summary><c>/build c number x y turnx turny turnz</c>, centimetres from the map's corner and whole degrees: nothing else</summary>
    private static bool TryRead(string line, out Ask ask)
    {
        ask = default;
        if (line.Length > LongestLine) return false;
        var words = line.Split(' ');
        if (words.Length != 8 || words[1] != "c") return false;
        Span<int> values = stackalloc int[6];
        for (var i = 0; i < values.Length; i++)
        {
            if (!int.TryParse(words[i + 2], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out values[i])) return false;
        }

        if (values[0] <= 0 || values[1] < 0 || values[2] < 0 || values[5] is < -360 or > 360) return false;
        ask = new Ask((uint)values[0], values[1], values[2], values[3], values[4], (values[5] + 360) % 360);
        return true;
    }

    /// <summary>A line of the build mode. A pace for the connection before it is read, then the line itself, then a pace for the leader</summary>
    internal async Task BuildLineAsync(PlayerEntity player, string line)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(line);
        if (!player.AllowCommand() || _catalogue.Count == 0) return;
        if (line.StartsWith("/build d ", StringComparison.Ordinal)) return; // pulling down is a later change
        if (!TryRead(line, out var ask) || !_catalogue.TryGetValue(ask.Number, out var building) || !building.Players ||
            ask.TurnX != building.TurnX || ask.TurnY != building.TurnY)
        {
            player.CountBadLine();
            return;
        }

        var (now, id) = ((time ?? TimeProvider.System).GetTimestamp(), player.Player.Id);
        if (_asks.TryGetValue(id, out var last) && (time ?? TimeProvider.System).GetElapsedTime(last, now) < LeaderPace) return;
        _asks[id] = now;
        await BuildAsync(player, building, ask);
    }

    /// <summary>Everything about a building that the game knows now; null when it may be asked. Nothing waits in it</summary>
    private Text? RefusesBuilding(PlayerEntity player, Building building, Ask ask, out Plot? plot, out List<(ItemInstance Item, byte Count)> takes)
    {
        (plot, takes) = (null, []);
        if (player.Dead) return Text.None;
        if (player.WhyNot(Activity.Found) is { } why) return why.Text ?? Text.None;
        if (player.Player.GuildId is not { } guild) return Texts.Lands.BuildNotLeader;
        var id = _owners.FirstOrDefault(x => x.Value.Guild == guild).Key; // no plot has the id 0
        if (id == 0 || RealMap(_plots[id].Map!) is not { } map || !ReferenceEquals(player.Map, map)) return Texts.Lands.NotOnPlot;
        var on = plot = _plots[id];
        var (left, top) = (map.Position.X + on.X * 100L, map.Position.Y + on.Y * 100L);
        var (right, bottom) = (left + on.Width * 100L, top + on.Height * 100L);
        if (player.PositionX < left || player.PositionX > right || player.PositionY < top || player.PositionY > bottom) return Texts.Lands.NotOnPlot;

        var there = _rows.Values.Where(x => x.PlotId == id).ToList();
        if (building.NeedsGroup is { } needed && !there.Any(x => _catalogue[x.Number].Group == needed)) return Texts.Lands.HouseFirst;
        if (building.Group is { } group && there.Any(x => _catalogue[x.Number].Group == group)) return Texts.Lands.AlreadyBuilt;
        var most = services.GetRequiredService<IOptions<GameOptions>>().Value.GuildLand.MaxDecorations;
        if (building.Group is null && there.Count(x => _catalogue[x.Number].Group is null) >= most) return Texts.Lands.TooMany;

        var (atX, atY) = ((long)map.Position.X + ask.X, (long)map.Position.Y + ask.Y);
        if (atX < left || atX > right || atY < top || atY > bottom) return Texts.Lands.NoRoom;
        var ground = new Footprint((int)atX, (int)atY, building.Ground!, ask.Turn);
        if (ground.Corners().Any(c => c.X < left - 0.5 || c.X > right + 0.5 || c.Y < top - 0.5 || c.Y > bottom + 0.5) ||
            there.Any(x => ground.Overlaps(Ground(map, x))) ||
            map.Entities.Any(e => e is not (GroundItem or HorseEntity or BuildingEntity) && !e.Dead && ground.Holds(e.PositionX, e.PositionY)) ||
            ground.Points(100).Any(p => !map.IsPositionInside(p.X, p.Y) ||
                                        map.IsAttr(new Coordinates((uint)p.X, (uint)p.Y), EMapAttributes.BLOCK | EMapAttributes.OBJECT | EMapAttributes.WATER)))
            return Texts.Lands.NoRoom;

        if (player.Player.Gold < building.Yang) return Texts.Lands.NotEnoughYang;
        foreach (var material in building.Materials ?? [])
        {
            var left_ = material!.Count;
            foreach (var stack in player.Spendable(material.Item))
            {
                if (left_ == 0) break;
                var take = (byte)Math.Min(left_, stack.Count);
                takes.Add((stack, take));
                left_ -= take;
            }

            if (left_ > 0) return Texts.Lands.NoMaterials;
        }

        return null;
    }

    private uint[] Numbers(string? group) => group is null ? [] : [.. _catalogue.Values.Where(x => x.Group == group).Select(x => x.Number)];

    /// <summary>
    /// Checked on the tick, then the yang and materials go with the building in one write (held as every price is, one at a time for each
    /// player), and the building appears when the database has it
    /// </summary>
    private async Task BuildAsync(PlayerEntity player, Building building, Ask ask)
    {
        // first who asks: only the guild's owner, not any general, and nobody else learns anything about the plot
        var owns = false;
        if (player.Player.GuildId is { } asked)
        {
            using var scope = scopes.CreateScope();
            var playerId = player.Player.Id;
            owns = await scope.ServiceProvider.GetRequiredService<GameDbContext>().Guilds.AnyAsync(x => x.Id == asked && x.OwnerId == playerId);
        }

        // then everything else, with no wait from here to the charge
        var takes = new List<(ItemInstance Item, byte Count)>();
        Plot? plot = null;
        var refusal = owns ? RefusesBuilding(player, building, ask, out plot, out takes) : Texts.Lands.BuildNotLeader;
        if (refusal is null && player.WriteBehind is null) refusal = Texts.Lands.BuildTryAgain;
        if (refusal is not null)
        {
            player.SendText(refusal);
            return;
        }

        var guild = player.Player.GuildId!.Value;
        var claim = new GuildBuildingClaim(guild, plot!.Id, building.Number, ask.X, ask.Y, ask.Turn, Numbers(building.Group), Numbers(building.NeedsGroup));
        try
        {
            using var move = MoveScope.Begin(MoveReason.GuildBuilding);
            var granted = await player.GrantAsync(new PlayerEntity.Grant([], Takes: takes, Cost: building.Yang, ConflictRefuses: true,
                InUnit: () => player.WriteBehind!.ClaimGuildBuilding(player.Player.Id, claim, player.Session)));
            if (!granted.Done)
            {
                player.SendText(Texts.Lands.BuildTryAgain);
                return;
            }
        }
        catch (StorageConflictException)
        {
            await RefreshAsync(); // what the database says now
            player.SendPoints();
            player.SendText(Texts.Lands.BuildTryAgain);
            return;
        }

        player.SendText(Texts.Lands.Built);
        await RefreshAsync();
        if (sync is not null) await sync.AnnounceChangedAsync(guild, 0); // the other channels show it too
    }
}
