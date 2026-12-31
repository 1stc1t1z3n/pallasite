using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Extensions;
using Pallasite.API.Game.Types;
using Pallasite.Game.Services;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.World;
using Pallasite.API.Packets.Guild;
using Pallasite.Game.Extensions;
using Pallasite.Game.Persistence;
using Pallasite.Game.World;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.Lands;

/// <summary>
/// Guild land (docs/design/guilds/guild-land.md): the plots of <c>lands.json</c>, who owns them and the agents on the free ones. Without the file there
/// is nothing: no agent, no packet. The database row decides who owns a plot; what is here is read from it and changes only after a commit.
/// Tick only, but for the start.
/// </summary>
internal sealed partial class LandService(ILogger<LandService> logger, IFileProvider files, IServiceProvider services, IServiceScopeFactory scopes,
    TimeProvider? time = null, SimulationThread? simulation = null, GuildSync? sync = null) : ILoadable
{
    private const string FileName = "lands.json";
    private const long MostBytes = 1024 * 1024;

    /// <summary>How near the agent the leader stands to buy, in centimetres</summary>
    private const int AgentReach = 2000;

    private readonly Dictionary<uint, (uint Guild, string Name)> _owners = [];
    private readonly Dictionary<uint, MonsterEntity> _agents = [];
    private readonly Dictionary<string, List<Plot>> _byMap = new(StringComparer.Ordinal);
    private Dictionary<uint, Plot> _plots = [];
    private World.World? _world;
    private int _asked, _applied;

    /// <summary>The NPC that sells, 0 without a plot file</summary>
    public uint AgentNpc { get; private set; }

    public async Task LoadAsync(CancellationToken token = default)
    {
        var info = files.GetFileInfo(FileName);
        if (!info.Exists) return;
        if (info.Length > MostBytes) throw new FatalLoadException($"{FileName}: the file is larger than {MostBytes} bytes");
        try
        {
            await using var stream = info.CreateReadStream();
            using var reader = new StreamReader(stream);
            Use(await reader.ReadToEndAsync(token));
            await LoadCatalogueAsync(token);
            foreach (var row in await ReadRowsAsync(token))
            {
                if (_plots.ContainsKey(row.Plot)) _owners[row.Plot] = (row.Guild, row.Name);
                else logger.LogWarning("Guild land: the guild {GuildId} owns the plot {PlotId}, which {File} does not have: the row is kept and not used", row.Guild, row.Plot, FileName);
            }

            foreach (var row in await ReadBuildingsAsync(token))
            {
                if (Known(row)) _rows[row.Id] = row;
                else logger.LogWarning("Guild land: the building {Id} (number {Number}, plot {PlotId}) is not in the files: the row is kept and not used", row.Id, row.Number, row.PlotId);
            }
        }
        catch (Exception e) when (e is not (OperationCanceledException or FatalLoadException))
        {
            throw new FatalLoadException($"{FileName}: guild land cannot be read: {e.Message}");
        }

        if (sync is not null) sync.GuildChanged += OnGuildChanged;
        logger.LogInformation("Guild land: {Count} plots read", _plots.Count);
    }

    internal void Use(string text)
    {
        if (!LandFile.TryParse(text, out var file, out var error)) throw new FatalLoadException($"{FileName}: {error}");
        AgentNpc = file.Agent;
        _plots = file.Lands!.ToDictionary(x => x!.Id, x => x!);
        _byMap.Clear();
        foreach (var plot in _plots.Values.OrderBy(x => x.Id))
        {
            if (!_byMap.TryGetValue(plot.Map!, out var list)) _byMap[plot.Map!] = list = [];
            list.Add(plot);
        }
    }

    /// <summary>What only the loaded realm can say, and then an agent on every free plot of the maps this process runs</summary>
    internal void Validate(World.World world, IMonsterManager monsters)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(monsters);
        if (AgentNpc == 0) return;
        if (monsters.GetMonster(AgentNpc) is not { Type: EEntityType.NPC }) throw Fault($"agent {AgentNpc} is no NPC of mob_proto");
        foreach (var plot in _plots.Values)
        {
            if (world.GetMapByName(plot.Map!) is not { } found) throw Fault($"plot {plot.Id}: this server has no map {plot.Map}");
            if (found is not Map map) continue; // another process runs it
            var near = Dungeons.DungeonManager.Corner(map, plot.X, plot.Y);
            var far = Dungeons.DungeonManager.Corner(map, plot.X + plot.Width - 1, plot.Y + plot.Height - 1);
            if (!map.IsPositionInside(near.X, near.Y) || !map.IsPositionInside(far.X, far.Y)) throw Fault($"plot {plot.Id} is not inside the map {map.Name}");
            // by what the line spawns, whatever its file: monsters, stones and bosses may stand on a plot; a portal is a WARP or a GOTO, a teleporter an NPC
            if (map.SpawnPoints.Any(s => plot.Holds(s.X, s.Y) && PartyFinding.FinderCatalogue.Spawned(s, world.GetGroup, world.GetGroupCollection)
                    .Any(id => monsters.GetMonster(id) is { Type: EEntityType.NPC or EEntityType.WARP or EEntityType.GOTO })))
                throw Fault($"plot {plot.Id} lies over an NPC, a portal or a teleporter of {map.Name}");
            var stands = Dungeons.DungeonManager.Corner(map, plot.Agent.X, plot.Agent.Y);
            if (map.IsAttr(new Coordinates((uint)stands.X, (uint)stands.Y), EMapAttributes.BLOCK | EMapAttributes.OBJECT))
                throw Fault($"plot {plot.Id}: the agent stands on ground that cannot be walked");
        }

        ValidateCatalogue();
        _world = world;
        foreach (var plot in _plots.Values)
        {
            if (!_owners.ContainsKey(plot.Id)) PlaceAgent(plot);
        }

        foreach (var row in _rows.Values) Place(row);
        ValidateSmiths(monsters);
        SyncSmiths();

        static FatalLoadException Fault(string what) => new($"{FileName}: {what}");
    }

    private Map? RealMap(string name) => _world?.GetMapByName(name) as Map;

    private void PlaceAgent(Plot plot)
    {
        if (_agents.ContainsKey(plot.Id) || RealMap(plot.Map!) is not { } map) return;
        var at = Dungeons.DungeonManager.Corner(map, plot.Agent.X, plot.Agent.Y);
        var agent = new MonsterEntity(services.GetRequiredService<IMonsterManager>(), services.GetRequiredService<IDropProvider>(),
            services.GetRequiredService<IAnimationManager>(), services, map, logger, AgentNpc, at.X, at.Y);
        map.SpawnEntity(agent);
        _agents[plot.Id] = agent;
    }

    private void RemoveAgent(uint plotId)
    {
        if (!_agents.Remove(plotId, out var agent)) return;
        // by the plot's map: an agent just placed has no Map of its own until the map's next update
        RealMap(_plots[plotId].Map!)?.DespawnEntity(agent);
    }

    /// <summary>The plots of the map he entered (he is not on it yet for the rest of the game): the names of the owners first, then the list. Nothing on a map with no plot, or a copy of one</summary>
    internal void Entered(IPlayerEntity player, IMap on)
    {
        ArgumentNullException.ThrowIfNull(player);
        LoggedIn(player);
        if (on is not Map map || !_byMap.TryGetValue(map.Name, out var plots) || !ReferenceEquals(RealMap(map.Name), map)) return;
        var told = new HashSet<uint>();
        foreach (var plot in plots)
        {
            if (_owners.TryGetValue(plot.Id, out var owner) && told.Add(owner.Guild))
                player.Connection.Send(new GuildName { Id = owner.Guild, Name = owner.Name });
        }

        player.Connection.Send(new LandList { Lands = plots.Select(p => Element(map, p)).ToArray() });
    }

    private LandElement Element(Map map, Plot plot)
    {
        var at = Dungeons.DungeonManager.Corner(map, plot.X, plot.Y);
        return new LandElement
        {
            Id = plot.Id, X = (uint)at.X, Y = (uint)at.Y, Width = (uint)plot.Width * 100, Height = (uint)plot.Height * 100,
            GuildId = _owners.TryGetValue(plot.Id, out var owner) ? owner.Guild : 0,
        };
    }

    private async Task<List<(uint Plot, uint Guild, string Name)>> ReadRowsAsync(CancellationToken token)
    {
        using var scope = scopes.CreateScope();
        var rows = await scope.ServiceProvider.GetRequiredService<GameDbContext>().GuildLands.AsNoTracking()
            .Select(x => new { x.PlotId, x.GuildId, x.Guild.Name }).ToListAsync(token);
        return rows.Select(x => (x.PlotId, x.GuildId, x.Name)).ToList();
    }

    internal void OnGuildChanged(uint guildId)
    {
        // off the tick, also before there is one: the start may be reading too, so the first tick takes it
        if (simulation is { IsCurrent: false }) simulation.Posted.Enqueue(Refresh);
        else Refresh();
        void Refresh() => GameEventManager.RunWithoutWaiting(RefreshAsync(), logger);
    }

    /// <summary>Reads who owns what and changes what differs: the agent, the lists of those on the map, the notice and the guild windows</summary>
    internal async Task RefreshAsync()
    {
        if (AgentNpc == 0) return;
        var asked = ++_asked;
        var rows = await ReadRowsAsync(CancellationToken.None);
        var buildings = await ReadBuildingsAsync(CancellationToken.None);
        if (asked < _applied) return; // a later read is already here
        _applied = asked;
        Apply(buildings);
        var now = rows.Where(r => _plots.ContainsKey(r.Plot)).ToDictionary(r => r.Plot, r => (r.Guild, r.Name));
        foreach (var plot in _plots.Values)
        {
            var had = _owners.TryGetValue(plot.Id, out var before);
            var has = now.TryGetValue(plot.Id, out var after);
            if (had == has && (!had || before.Guild == after.Guild)) continue;
            _logins.Remove(before.Guild); // a plot freed or in new hands: the next login of either guild is written again
            _logins.Remove(after.Guild);
            _changed.Add(plot.Id);
            if (has)
            {
                _owners[plot.Id] = after;
                RemoveAgent(plot.Id);
            }
            else
            {
                _owners.Remove(plot.Id);
                PlaceAgent(plot);
            }

            Tell(plot, has ? after : null);
        }

        SyncSmiths();
    }

    private void Tell(Plot plot, (uint Guild, string Name)? owner)
    {
        if (_world is null) return;
        var map = RealMap(plot.Map!);
        foreach (var player in _world.GetPlayers())
        {
            // one who is entering is not on the map for the game yet, but got the old list already (Entered)
            var on = player.Map ?? (player as PlayerEntity)?.SpawnedOn;
            if (map is not null && ReferenceEquals(on, map))
            {
                if (owner is { } named) player.Connection.Send(new GuildName { Id = named.Guild, Name = named.Name });
                player.Connection.Send(new LandList { Lands = [Element(map, plot)] });
            }

            if (owner is { } bought)
            {
                player.SendChatNotice(Texts.Lands.Sold.Format(player.Language, bought.Name));
                if (player is PlayerEntity member && member.Player.GuildId == bought.Guild)
                    GameEventManager.RunWithoutWaiting(member.RefreshGuildAsync(), logger); // the window learns it has land
            }
        }
    }

    /// <summary>The free plot the agent with this vid stands on, or null</summary>
    internal Plot? PlotOfAgent(uint vid)
    {
        foreach (var (id, agent) in _agents)
        {
            if (agent.Vid == vid) return _plots[id];
        }

        return null;
    }

    /// <summary>Everything about a purchase that the game knows now; null when the player may buy. Nothing waits in it</summary>
    private Text? Refuses(PlayerEntity player, Plot plot)
    {
        if (player.WhyNot(Activity.Found) is { } why) return why.Text ?? Text.None;
        if (_owners.ContainsKey(plot.Id) || !_agents.TryGetValue(plot.Id, out var agent)) return Texts.Lands.Taken;
        if (player.Player.GuildId is not { } guild) return Texts.Lands.NotLeader;
        if (_owners.Values.Any(x => x.Guild == guild)) return Texts.Lands.OnePlot;
        if (!ReferenceEquals(player.Map, agent.Map) || player.DistanceTo(agent) > AgentReach) return Texts.Lands.TooFar;
        return player.Player.Gold < plot.Price ? Texts.Lands.NotEnoughYang : null;
    }

    /// <summary>What keeps this player from buying this plot, with the guild read from the database</summary>
    internal async Task<(Text? Refusal, uint Guild)> CheckAsync(PlayerEntity player, Plot plot)
    {
        if (Refuses(player, plot) is { } early) return (early, 0);
        var (id, playerId) = (player.Player.GuildId!.Value, player.Player.Id);
        using var scope = scopes.CreateScope(); // not the player's: another read of his may be running
        var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
        var guild = await db.Guilds.AsNoTracking().Where(x => x.Id == id)
            .Select(x => new { x.Level, HasLand = x.Land != null, Leads = x.OwnerId == playerId }) // the owner, as the claim reads it
            .SingleOrDefaultAsync();
        if (guild is not { Leads: true }) return (Texts.Lands.NotLeader, 0);
        if (guild.HasLand) return (Texts.Lands.OnePlot, 0);
        return guild.Level < plot.GuildLevel ? (Texts.Lands.Level, 0) : (null, id);
    }

    /// <summary>
    /// The leader buys: checked and the yang held on the tick, the plot and the charge written as one unit, and the world changes only when the
    /// database has it. One at a time for each player (the yang hold).
    /// </summary>
    internal async Task BuyAsync(PlayerEntity player, uint plotId)
    {
        if (!_plots.TryGetValue(plotId, out var plot)) return;
        var (refusal, guild) = await CheckAsync(player, plot);
        refusal ??= Refuses(player, plot); // things may have changed during the reads; no wait from here to the charge
        var account = player.Connection.AccountId;
        if (refusal is null && (player.WriteBehind is null || account is null || player.Player.GuildId != guild)) refusal = Texts.Lands.TryAgain;
        if (refusal is not null)
        {
            player.SendText(refusal);
            return;
        }

        var price = (int)plot.Price;
        bool committing = false, unknown = false;
        player.BeginYang(); // no snapshot of the player is written on its own until the outcome is known, and no second purchase starts
        try
        {
            using var move = MoveScope.Begin(MoveReason.GuildLand);
            using var unit = player.BeginCommitUnit();
            using (player.AssemblingYang()) player.AddPoint(EPoint.GOLD, -price);
            player.WriteBehind!.ClaimGuildLand(player.Player.Id, plot.Id, guild, (time ?? TimeProvider.System).GetUtcNow().UtcDateTime, player.Session);
            committing = true;
            await unit.CommitAsync();
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            // a conflict refuses the whole unit: nothing was charged
            if (e is StorageConflictException || player.KnownNotWritten(e, committing, "purchase of guild land"))
            {
                Market.MarketService.GiveBack(player, account!.Value, price); // at most up to the yang limit, the rest to his box
                player.SendPoints();
                await RefreshAsync(); // what the database says now
                player.SendText(_owners.ContainsKey(plot.Id) ? Texts.Lands.Taken : Texts.Lands.TryAgain);
                if (e is not StorageConflictException) logger.LogWarning(e, "A plot bought by {Name} was not written", player.Name);
            }
            else
            {
                unknown = true;
                await RefreshAsync();
            }

            return;
        }
        finally
        {
            player.EndYang(unknown);
        }

        player.SendPoints();
        player.SendText(Texts.Lands.Bought);
        await RefreshAsync();
        if (sync is not null) await sync.AnnounceChangedAsync(guild, 0); // the other processes, and the members' windows there
    }
}
