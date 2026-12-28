using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Guild;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Entities;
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

    /// <summary>There is a building file: <c>/build</c> is the build mode's line, and without one it is chat like any other</summary>
    internal bool Builds => _catalogue.Count > 0;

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

        ValidateAlchemists();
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
        // one whose number changed (an alchemist's ore) goes and comes again
        foreach (var gone in _rows.Keys.Where(id => !now.TryGetValue(id, out var row) || row.Number != _rows[id].Number).ToList()) Remove(gone);
        foreach (var row in now.Values)
        {
            if (_rows.TryAdd(row.Id, row)) Place(row);
        }
    }

    private Footprint Ground(Map map, GuildBuilding row) =>
        new((int)map.Position.X + row.X, (int)map.Position.Y + row.Y, _catalogue[row.Number].Ground!, row.Turn);

    private void Cover(Map map, GuildBuilding row, Footprint ground)
    {
        var plot = _plots[row.PlotId];
        var (left, top) = ((int)map.Position.X + plot.X * 100, (int)map.Position.Y + plot.Y * 100);
        map.Cover(row.PlotId, (left, top, left + plot.Width * 100, top + plot.Height * 100), row.Id, ground);
        map.Wall(row.Id, [.. _catalogue[row.Number].Walls?.Select(w => ground with { Ground = w! }) ?? []], row.PlotId); // none when its shape is not known
    }

    /// <summary>Before the first monsters of a map: the ground its buildings cover and their walls, as read at the load</summary>
    internal void Cover(Map map)
    {
        foreach (var row in _rows.Values)
        {
            if (_plots[row.PlotId].Map == map.Name) Cover(map, row, Ground(map, row));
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
        Cover(map, row, ground);
        map.SpawnEntity(entity);
        _built[row.Id] = entity;
        _changed.Add(row.PlotId);
        // whoever is inside its walls (he came while it was written) is put at the nearest free ground: players, monsters and stones, never an NPC
        foreach (var inside in map.Entities.OfType<Entity>()
                     .Where(e => e is PlayerEntity or MonsterEntity { Proto.Type: EEntityType.MONSTER or EEntityType.STONE }).ToList())
        {
            if (!map.InWall(inside.PositionX, inside.PositionY)) continue;
            var player = inside as PlayerEntity;
            if ((map.OutOfWalls(inside.PositionX, inside.PositionY) ?? player?.TownPointOn(map)) is not var (x, y)) continue;
            if (player is null) inside.PushAndTell(x, y);
            else player.ThroughADoor(x, y); // his trade and his shop close first, and he is shown again where he now is
        }
    }

    /// <summary>
    /// Who enters the world on a plot of another guild's that has walls on it may be shut in between them, with no way out of his own: he is put
    /// just outside the plot, at the nearest edge with free ground. Null for everybody else
    /// </summary>
    internal (int X, int Y)? OffAnotherPlot(Map map, PlayerEntity player)
    {
        foreach (var plot in _rows.Values.Where(x => _catalogue[x.Number].Walls is { Count: > 0 }).Select(x => _plots[x.PlotId]).Distinct())
        {
            if (plot.Map != map.Name || !_owners.TryGetValue(plot.Id, out var owner) || owner.Guild == player.Player.GuildId) continue;
            var (left, top) = ((int)map.Position.X + plot.X * 100, (int)map.Position.Y + plot.Y * 100);
            var (right, bottom) = (left + plot.Width * 100, top + plot.Height * 100);
            var (x, y) = (player.PositionX, player.PositionY);
            if (x < left || x > right || y < top || y > bottom) continue;
            // along each edge: beside him, and at every quarter of it
            var edges = new List<(int X, int Y)> { (left - 100, y), (right + 100, y), (x, top - 100), (x, bottom + 100) };
            for (var i = 0; i <= 4; i++)
            {
                var (alongX, alongY) = (left + (right - left) * i / 4, top + (bottom - top) * i / 4);
                edges.AddRange([(left - 100, alongY), (right + 100, alongY), (alongX, top - 100), (alongX, bottom + 100)]);
            }

            foreach (var edge in edges.OrderBy(e => Math.Abs(e.X - x) + Math.Abs(e.Y - y)))
            {
                if (map.CanBePut(x, y, edge.X, edge.Y)) return edge;
            }

            return player.TownPointOn(map);
        }

        return null;
    }

    private void Remove(uint id)
    {
        if (!_rows.Remove(id, out var row) || RealMap(_plots[row.PlotId].Map!) is not { } map) return;
        _changed.Add(row.PlotId);
        map.Uncover(row.PlotId, id);
        map.Unwall(id);
        if (_built.Remove(id, out var entity)) map.DespawnEntity(entity);
    }

    private readonly record struct Ask(uint Number, int X, int Y, int TurnX, int TurnY, int Turn);

    private enum LineRead { Asks, NotALineOfTheMode, Forged }

    /// <summary>
    /// <c>/build c number x y turnx turny turnz</c>, centimetres from the map's corner and whole degrees. Forged is only what the build mode can
    /// never send: its form with a number or a place below zero, or a turn of more than a circle. Anything else that is not that form may be
    /// what somebody typed
    /// </summary>
    private static LineRead Read(string line, out Ask ask)
    {
        ask = default;
        if (line.Length > LongestLine) return LineRead.NotALineOfTheMode;
        var words = line.Split(' ');
        if (words.Length != 8 || words[1] != "c") return LineRead.NotALineOfTheMode;
        Span<int> values = stackalloc int[6];
        for (var i = 0; i < values.Length; i++)
        {
            if (!int.TryParse(words[i + 2], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out values[i])) return LineRead.NotALineOfTheMode;
        }

        if (values[0] <= 0 || values[1] < 0 || values[2] < 0 || values[5] is < -360 or > 360) return LineRead.Forged;
        ask = new Ask((uint)values[0], values[1], values[2], values[3], values[4], (values[5] + 360) % 360);
        return LineRead.Asks;
    }

    /// <summary>
    /// A line of the build mode. The pace of commands before it is read (a flood counts there), then the line itself; one building a second for
    /// each character. A client whose list differs from the file is told no, and counts as nothing
    /// </summary>
    internal async Task BuildLineAsync(PlayerEntity player, string line)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(line);
        if (!player.AllowCommand()) return;
        if (line.StartsWith("/build d ", StringComparison.Ordinal))
        {
            // a number that is no id is what somebody typed
            if (line.Length <= LongestLine && uint.TryParse(line.AsSpan("/build d ".Length), NumberStyles.None, CultureInfo.InvariantCulture, out var vid))
            {
                if (Paced(player)) await PullDownAsync(player, vid);
            }
            else player.SendText(Texts.Lands.CannotBuild);

            return;
        }

        var read = Read(line, out var ask);
        if (read == LineRead.Forged)
        {
            player.CountBadLine();
            return;
        }

        if (read != LineRead.Asks || !_catalogue.TryGetValue(ask.Number, out var building) || !building.Players ||
            ask.TurnX != building.TurnX || ask.TurnY != building.TurnY)
        {
            player.SendText(Texts.Lands.CannotBuild);
            return;
        }

        if (Paced(player)) await BuildAsync(player, building, ask);
    }

    /// <summary>One building or pulling down a second for each character</summary>
    private bool Paced(PlayerEntity player)
    {
        var clock = time ?? TimeProvider.System;
        if (player.LastBuildAsk != 0 && clock.GetElapsedTime(player.LastBuildAsk) < LeaderPace) return false;
        player.LastBuildAsk = clock.GetTimestamp();
        return true;
    }

    /// <summary>
    /// The owner of the guild, standing on its plot, pulls a building of that plot down, by the id the client saw it with (our choice, no
    /// public source). Nothing comes back. The row goes in one statement that checks the owner again, then the world follows the database.
    /// </summary>
    private async Task PullDownAsync(PlayerEntity player, uint vid)
    {
        if (player.Player.GuildId is not { } guild) return;
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
        var playerId = player.Player.Id;
        if (!await db.Guilds.AnyAsync(x => x.Id == guild && x.OwnerId == playerId))
        {
            player.SendText(Texts.Lands.PullDownNotLeader);
            return;
        }

        if (player.Dead || player.WhyNot(Activity.Found) is not null) return;
        if (OwnPlotUnder(player, guild) is not { } own)
        {
            player.SendText(Texts.Lands.NotOnPlot);
            return;
        }

        // a building of another plot, or one that is gone: nothing
        var id = _built.FirstOrDefault(x => x.Value.Vid == vid).Key; // no building has the id 0
        if (!_rows.TryGetValue(id, out var row) || row.PlotId != own.Plot.Id) return;

        var plotId = own.Plot.Id;
        // under the guild's lock, as the claim and a new member take it: a member is never counted against an altar that is going
        var deleted = await TransientFailures.TransactionAsync(db, async () =>
        {
            await Persistence.Entities.Guilds.Guild.LockAsync(db, guild, CancellationToken.None);
            return await db.GuildBuildings.Where(x => x.Id == id && x.PlotId == plotId &&
                    db.GuildLands.Any(l => l.PlotId == plotId && db.Guilds.Any(g => g.Id == l.GuildId && g.OwnerId == playerId))).ExecuteDeleteAsync() == 1;
        }, CancellationToken.None);
        if (deleted) player.SendText(Texts.Lands.PulledDown);
        // also when nothing was deleted: the answer of a delete that landed may have been lost, and the world follows the database
        var wasAltar = row.Level > 0;
        await RefreshAsync();
        if (wasAltar) TellMemberLimit(guild);
        if (sync is not null) await sync.AnnounceChangedAsync(guild, 0);
    }

    /// <summary>The altar changed the member limit: the members here read it again for their guild window (the announcement does the other processes)</summary>
    private void TellMemberLimit(uint guild)
    {
        foreach (var member in _world!.GetGuildMembers(guild)) GameEventManager.RunWithoutWaiting(member.RefreshGuildAsync(), logger);
    }

    /// <summary>The guild's plot, when the player stands on it</summary>
    private (Plot Plot, Map Map)? OwnPlotUnder(PlayerEntity player, uint guild)
    {
        var id = _owners.FirstOrDefault(x => x.Value.Guild == guild).Key; // no plot has the id 0
        if (id == 0 || RealMap(_plots[id].Map!) is not { } map || !ReferenceEquals(player.Map, map)) return null;
        var plot = _plots[id];
        var (x, y) = (player.PositionX - (map.Position.X + plot.X * 100L), player.PositionY - (map.Position.Y + plot.Y * 100L));
        return x < 0 || y < 0 || x > plot.Width * 100L || y > plot.Height * 100L ? null : (plot, map);
    }

    /// <summary>Everything about a building that the game knows now; null when it may be asked. Nothing waits in it</summary>
    private Text? RefusesBuilding(PlayerEntity player, Building building, Ask ask, out Plot? plot, out List<(ItemInstance Item, byte Count)> takes)
    {
        (plot, takes) = (null, []);
        if (player.Dead) return Text.None;
        if (player.WhyNot(Activity.Found) is { } why) return why.Text ?? Text.None;
        if (player.Player.GuildId is not { } guild) return Texts.Lands.BuildNotLeader;
        if (OwnPlotUnder(player, guild) is not var (on, map)) return Texts.Lands.NotOnPlot;
        plot = on;
        var id = on.Id;
        var (left, top) = (map.Position.X + on.X * 100L, map.Position.Y + on.Y * 100L);
        var (right, bottom) = (left + on.Width * 100L, top + on.Height * 100L);

        var (atX, atY) = ((long)map.Position.X + ask.X, (long)map.Position.Y + ask.Y);
        if (atX < left || atX > right || atY < top || atY > bottom) return Texts.Lands.NoRoom;
        var ground = new Footprint((int)atX, (int)atY, building.Ground!, ask.Turn);
        if (ground.Corners().Any(c => c.X < left - 0.5 || c.X > right + 0.5 || c.Y < top - 0.5 || c.Y > bottom + 0.5) ||
            map.Entities.Any(e => e is not (GroundItem or HorseEntity or BuildingEntity or PlayerEntity { Invisible: true }) && !e.Dead && ground.Holds(e.PositionX, e.PositionY)) ||
            ground.Points(100).Any(p => !map.IsPositionInside(p.X, p.Y) ||
                                        map.IsMapAttr(new Coordinates((uint)p.X, (uint)p.Y), EMapAttributes.BLOCK | EMapAttributes.OBJECT | EMapAttributes.WATER)))
            return Texts.Lands.NoRoom;

        if (PlotRefuses(building, ask, _rows.Values.Where(x => x.PlotId == id), MaxDecorations) is { } taken) return taken;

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

    private int MaxDecorations => services.GetRequiredService<IOptions<GameOptions>>().Value.GuildLand.MaxDecorations;

    /// <summary>
    /// What the other buildings of a plot say to one more: the house first, one of a group, the decorations' limit and no ground in common.
    /// Asked of what this process knows, to answer at once, and again of the database's rows as the claim is written. It reads only what the
    /// start fixed. Ground in centimetres from the map's corner, as the rows have it
    /// </summary>
    private Text? PlotRefuses(Building building, Ask ask, IEnumerable<GuildBuilding> rows, int most)
    {
        var there = rows.Where(x => _catalogue.ContainsKey(x.Number)).ToList();
        if (building.AltarLevel > 0)
        {
            var standing = there.Max(x => (int?)_catalogue[x.Number].AltarLevel) ?? 0;
            if (building.AltarLevel <= standing) return Texts.Lands.AlreadyBuilt;
            if (building.AltarLevel > standing + 1) return Texts.Lands.AltarOneByOne;
            there.RemoveAll(x => _catalogue[x.Number].AltarLevel > 0); // the lower one goes: it is in the way of nothing
        }

        if (building.NeedsGroup is { } needed && !there.Any(x => _catalogue[x.Number].Group == needed)) return Texts.Lands.HouseFirst;
        if (building.Group is { } group && there.Any(x => _catalogue[x.Number].Group == group)) return Texts.Lands.AlreadyBuilt;
        if (building.Group is null && there.Count(x => _catalogue[x.Number].Group is null) >= most) return Texts.Lands.TooMany;
        var ground = new Footprint(ask.X, ask.Y, building.Ground!, ask.Turn);
        return there.Any(x => ground.Overlaps(new Footprint(x.X, x.Y, _catalogue[x.Number].Ground!, x.Turn))) ? Texts.Lands.NoRoom : null;
    }

    /// <summary>
    /// Checked on the tick, then the yang and materials go with the building in one write (held as every price is, one at a time for each
    /// player), and the building appears when the database has it
    /// </summary>
    private async Task BuildAsync(PlayerEntity player, Building building, Ask ask)
    {
        // first who asks: only the guild's owner, not any general, and nobody else learns anything about the plot
        var owns = false;
        var levelUp = true; // for a step of the altar: a level gained since the last one, or the highest there is
        if (player.Player.GuildId is { } asked)
        {
            using var scope = scopes.CreateScope();
            var playerId = player.Player.Id;
            var row = await scope.ServiceProvider.GetRequiredService<GameDbContext>().Guilds.Where(x => x.Id == asked && x.OwnerId == playerId)
                .Select(x => new { x.Level, x.AltarStepLevel }).FirstOrDefaultAsync();
            owns = row is not null;
            levelUp = row is not null && (row.Level > row.AltarStepLevel || row.Level >= GuildConstants.MAX_LEVEL);
        }

        // then everything else, with no wait from here to the charge
        var takes = new List<(ItemInstance Item, byte Count)>();
        Plot? plot = null;
        var refusal = owns ? RefusesBuilding(player, building, ask, out plot, out takes) : Texts.Lands.BuildNotLeader;
        if (refusal is null && building.AltarLevel > 0 && !levelUp) refusal = Texts.Lands.AltarNeedsLevel;
        if (refusal is null && player.WriteBehind is null) refusal = Texts.Lands.BuildTryAgain;
        if (refusal is not null)
        {
            player.SendText(refusal);
            return;
        }

        var guild = player.Player.GuildId!.Value;
        var most = MaxDecorations;
        var claim = new GuildBuildingClaim(guild, plot!.Id, building.Number, ask.X, ask.Y, ask.Turn, rows => PlotRefuses(building, ask, rows, most) is null, building.AltarLevel);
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
        if (building.AltarLevel > 0) TellMemberLimit(guild);
        if (sync is not null) await sync.AnnounceChangedAsync(guild, 0); // the other channels show it too
    }
}
