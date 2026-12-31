using System.Collections.Immutable;
using DungeonManager = Pallasite.Game.Dungeons.DungeonManager;
using System.Diagnostics;
using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Pallasite.API.Packets.Guild;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Core.Timekeeping;
using Pallasite.API.Game.Party;
using Pallasite.API.Game.Types.Monsters;
using Pallasite.API.Game.World;
using Pallasite.Core.Utils;
using Pallasite.Game.Extensions;
using Pallasite.Game.Features;
using Pallasite.Game.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Pallasite.Game.PacketHandlers.Game;
using Pallasite.Game.PlayerUtils;
using Pallasite.Game.World.Entities;
using Pallasite.Game.Quest;

#pragma warning disable CA5394 // the DI's Random: SecureRandom (crypto) in production, a fixed one in tests (S1-81)

namespace Pallasite.Game.World;

public partial class World : IWorld
{
    private readonly ILogger<World> _logger;
    private uint _vid;
    private readonly Grid<IMap> _world = new(0, 0);
    private readonly Dictionary<string, IMap> _maps = new();
    // ponytail: EnterGame/logout still run on the connection threads (S1-53), so _players is guarded by a short
    // lock and the VID is an Interlocked counter; S1-60 moves the handlers into the tick and the lock can go
    private readonly Dictionary<string, IPlayerEntity> _players = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<uint, IPlayerEntity> _byPid = new(); // the same players by character id, under the same lock
    private readonly Dictionary<uint, TimeSpan> _onTheWay = []; // the tick's: who left to load another map, and until when he is waited for
    private static readonly TimeSpan LoadingWait = TimeSpan.FromSeconds(60);
    private TimeSpan _elapsed;
    private readonly Lock _playersLock = new();
    private readonly SimulationThread? _simulation;

    // S1-60: how much waited for a tick, when something did (a tick with nothing queued records nothing: two Records
    // on the empty tick cost 8 %, rule 5; TickDuration counts all the ticks). No tags: Record allocates nothing
    private static readonly System.Diagnostics.Metrics.Histogram<int> PlayersQueued =
        GameServer.Meter.CreateHistogram<int>("TickPlayersQueued", description: "Players with packets for the tick");

    private static readonly System.Diagnostics.Metrics.Histogram<int> PacketsQueued =
        GameServer.Meter.CreateHistogram<int>("TickPacketsQueued",
            description: "Packets and placements the tick ran from the players' inboxes (S1-60)");

    private static readonly System.Diagnostics.Metrics.Histogram<int> WorkPosted =
        GameServer.Meter.CreateHistogram<int>("TickWorkPosted",
            description: "Work posted to the tick: commands, warps, the parts of handlers and logouts (S1-60)");

    private static readonly System.Diagnostics.Metrics.Histogram<int> WorkPostedLeft =
        GameServer.Meter.CreateHistogram<int>("TickWorkPostedLeft",
            description: "Posted work left for the next tick when one tick's share of time for it ran out");

    /// <summary>
    /// The time of a tick for the posted work, half of the 10 ms of the usual tick rate: what is left waits for the next tick.
    /// ponytail: a constant; an option when a server shows TickWorkPostedLeft often
    /// </summary>
    internal static readonly TimeSpan PostedBudget = TimeSpan.FromMilliseconds(5);
    private TickPacketHandlers? _handlers;
    private readonly Dictionary<uint, SpawnGroup> _groups = new();
    private readonly Dictionary<uint, SpawnGroupCollection> _groupCollections = new();

    private readonly Dictionary<uint, Shop> _staticShops = new();

    private IRedisSubscriber? _mapSubscriber;
    private readonly IItemManager _itemManager;
    private readonly ICacheManager _cacheManager;
    private readonly INpcShopProvider _shopProvider;
    private readonly ISpawnGroupProvider _spawnGroupProvider;
    private readonly IServiceProvider _serviceProvider;
    private readonly Random _random;
    private readonly IPartyManager _parties;
    private readonly GameEvents _events;

    public World(ILogger<World> logger, IItemManager itemManager,
        ICacheManager cacheManager, ISpawnGroupProvider spawnGroupProvider,
        IServiceProvider serviceProvider, INpcShopProvider shopProvider, IPartyManager parties)
    {
        _parties = parties;
        _logger = logger;
        _itemManager = itemManager;
        _cacheManager = cacheManager;
        _spawnGroupProvider = spawnGroupProvider;
        _serviceProvider = serviceProvider;
        _random = serviceProvider.GetService<Random>() ?? SecureRandom.Instance;
        _simulation = serviceProvider.GetService<SimulationThread>();
        _events = serviceProvider.GetService<GameEvents>() ?? new GameEvents();
        _shopProvider = shopProvider;
        _vid = 0;
    }

    public async Task LoadAsync(CancellationToken token = default)
    {
        var groups = await _spawnGroupProvider.GetSpawnGroupsAsync();
        foreach (var g in groups)
        {
            _groups[g.Id] = g;
        }

        var spawnGroups = await _spawnGroupProvider.GetSpawnGroupCollectionsAsync();
        foreach (var g in spawnGroups)
        {
            _groupCollections[g.Id] = g;
        }

        var atlasProvider = _serviceProvider.GetRequiredService<IAtlasProvider>();
        var maps = await atlasProvider.GetAsync(this);
        foreach (var map in maps)
        {
            _maps[map.Name] = map;
        }


        // Initialize world grid and place maps on it
        var maxX = _maps.Max(x => x.Value.Position.X + x.Value.Width * Map.MAP_UNIT);
        var maxY = _maps.Max(x => x.Value.Position.Y + x.Value.Height * Map.MAP_UNIT);
        _world.Resize(maxX / Map.MAP_UNIT, maxY / Map.MAP_UNIT);
        foreach (var map in _maps.Values)
        {
            for (var x = map.UnitX; x < map.UnitX + map.Width; x++)
            {
                for (var y = map.UnitY; y < map.UnitY + map.Height; y++)
                {
                    _world.Set(x, y, map);
                }
            }
        }

        await LoadRemoteMapsAsync();
    }

    /// <summary>
    /// Initialize maps, spawn monsters etc
    /// Must be loaded via <see cref="LoadAsync"/> first
    /// </summary>
    private Channels.ChannelInfo Channel => _serviceProvider.GetService<Channels.ChannelInfo>() ?? Channels.ChannelInfo.Default;

    public async Task InitAsync()
    {
        var channel = Channel;
        var port = _serviceProvider.GetRequiredService<IServerBase>().Port;
        if (channel.WarnsOfOldKeys)
            _logger.LogWarning("Game:Channels lists {Count} channels and the keys of the version before channels are still written (channel 1): turn them off with Hosting:LegacyMapKeys=false once every process of the realm runs this version", channel.All.Count);
        if (!channel.IsEntry(port))
            _logger.LogInformation("Channel {Id}: this process listens on {Port}, not on {Entry}, the entry of the channel (Game:Channels): one core of it", channel.Id, port, channel.EntryPort);
        LeaveOutUnknownMonsters(); // the groups were read while the monsters' table still loaded: here it is whole, and nothing stands yet
        foreach (var map in _maps.Values)
        {
            if (map is Map m)
            {
                await m.InitializeAsync();
            }
        }

        var stable = _serviceProvider.GetService<IOptions<GameOptions>>()?.Value.Horse.StableBoyVnum ?? 0;
        if (stable != 0 && !_maps.Values.OfType<Map>().Any(m => m.SpawnPoints.Any(p => p.Monster == stable)) &&
            !_groups.Values.Any(g => g.Leader == stable || g.Members.Any(x => x.Id == stable)))
            _logger.LogWarning("Game:Horse:StableBoyVnum {Vnum} stands on no map of this server: nobody can hire a horse", stable);

        _serviceProvider.GetService<PartyFinding.PartyFinder>()?.Load(); // the bosses of the maps, now that their spawn files are read
        LoadShops();
        _serviceProvider.GetService<Teleporters.TeleporterManager>()?.Validate(this);
        _serviceProvider.GetService<Fishing.FishingService>()?.Validate(this);
        _serviceProvider.GetService<Quiz.QuizService>()?.Validate(this);
        _serviceProvider.GetService<KingdomWar.KingdomWarService>()?.Validate(this, _serviceProvider.GetRequiredService<IMonsterManager>(), _itemManager,
            _serviceProvider.GetService<DungeonManager>());
        _serviceProvider.GetService<Lands.LandService>()?.Validate(this, _serviceProvider.GetRequiredService<IMonsterManager>());
        _serviceProvider.GetService<Mining.MiningService>()?.Validate(this, _serviceProvider.GetRequiredService<IMonsterManager>());
        _serviceProvider.GetService<Jewellery.JewelleryOres>()?.Validate(_itemManager,
            _serviceProvider.GetService<IOptions<SkillsOptions>>()?.Value ?? new SkillsOptions());
        var keepers = _serviceProvider.GetService<INpcShopProvider>()?.Shops ?? [];
        _serviceProvider.GetService<Brewing.BrewingService>()?.Validate(_serviceProvider.GetRequiredService<IMonsterManager>());
        _serviceProvider.GetService<Alchemist.AlchemistService>()?.Validate(_serviceProvider.GetRequiredService<IMonsterManager>(), keepers.IsDefault ? [] : keepers);
        var nameItem = _serviceProvider.GetService<IOptions<GameOptions>>()?.Value.Horse.NameItem ?? 0;
        if (nameItem != 0 && _itemManager.GetItem(nameItem) is null)
            _logger.LogWarning("Game:Horse:NameItem {Item} is not an item of the table: nobody can name a horse", nameItem);
        foreach (var (place, at) in _serviceProvider.GetService<IOptions<GameOptions>>()?.Value.Quests.Places ?? [])
        {
            if (GetMapByName(at.Map) is null) _logger.LogWarning("Game:Quests:Places:{Place}: the map {Map} is not a map of this process", place, at.Map);
        }

        var portals = _serviceProvider.GetService<IOptions<GameOptions>>()?.Value.Portals ?? new PortalOptions();
        foreach (var name in portals.MinLevel.Keys)
        {
            if (!_maps.Keys.Contains(name, StringComparer.OrdinalIgnoreCase))
                _logger.LogWarning("Game:Portals:MinLevel has {Map}, and this server has no map with that name", name);
        }

        // the session key lives as long as the connection answers its pings: with the pong check off a silent client keeps a connection with no key
        if (_serviceProvider.GetService<IOptionsMonitor<HostingOptions>>()?.Get(HostingOptions.MODE_GAME).PongTimeout <= TimeSpan.Zero)
            throw new FatalLoadException("Hosting:game:PongTimeout must be above 0: the session of a connection lasts as long as it answers its pings");

        foreach (var name in _serviceProvider.GetService<IOptions<GameOptions>>()?.Value.Maps.Closed ?? [])
        {
            if (!_maps.Keys.Contains(name, StringComparer.OrdinalIgnoreCase))
                throw new FatalLoadException($"Game:Maps:Closed has {name}, and this server has no map with that name");
        }

        CheckKingdomsAndStones();

        var pvp = _serviceProvider.GetService<IOptions<GameOptions>>()?.Value.Pvp;
        foreach (var name in pvp is { Modes: true } ? pvp.HomeMaps.Keys : Enumerable.Empty<string>())
        {
            if (!_maps.Keys.Contains(name, StringComparer.OrdinalIgnoreCase))
                _logger.LogWarning("Game:Pvp:HomeMaps has {Map}, and this server has no map with that name", name);
        }

        var respawn = _serviceProvider.GetService<IOptions<GameOptions>>()?.Value.Respawn;
        foreach (var name in respawn?.DynamicMaps.Keys.ToArray() ?? Array.Empty<string>())
        {
            if (!_maps.Keys.Contains(name, StringComparer.OrdinalIgnoreCase))
                _logger.LogWarning("Game:Respawn:DynamicMaps has {Map}, and this server has no map with that name", name);
        }
        _serviceProvider.GetService<DungeonManager>()?.Validate(this);
    }

    /// <summary>
    /// Where each kingdom starts is warned about, not refused: a realm may run with some of the maps, and a login that cannot be served there is
    /// already handled. Spirit stones that an owner lists must be items; the built-in ones are not asked for, a small item table may lack them
    /// </summary>
    private void CheckKingdomsAndStones()
    {
        if (_serviceProvider.GetService<IOptions<GameOptions>>()?.Value is not { } options) return;
        foreach (var (kingdom, town) in options.Empire.Where(e => e.Value.X != 0 || e.Value.Y != 0).OrderBy(e => e.Key))
        {
            if (GetMapAt(town.X, town.Y) is not { } map)
                _logger.LogWarning("Game:Empire:{Kingdom}: no map of this server is at {X}, {Y}", (int)kingdom, town.X, town.Y);
            else if (options.Maps.IsClosed(map.Name))
                _logger.LogWarning("Game:Empire:{Kingdom}: the start is on {Map}, which is in Game:Maps:Closed", (int)kingdom, map.Name);
        }

        if (ReferenceEquals(options.Drops.SpiritStones, DropOptions.OriginalSpiritStones)) return;
        var unknown = options.Drops.SpiritStones.Where(id => _itemManager.GetItem(id) is null).ToList();
        if (unknown.Count > 0) throw new FatalLoadException($"Game:Drops:SpiritStones has {string.Join(", ", unknown)}, not in the items' table");
    }

    /// <summary>The groups and collections that had nobody known and were left out: said once already, so the maps say nothing of them</summary>
    internal HashSet<(ESpawnPointType Type, uint Id)> LeftOut { get; } = [];

    /// <summary>
    /// A number of group.txt that the monsters' table does not have is said once and left out for good: the rest of its group stands, led by the
    /// first known member when the leader is the unknown one. A group with nobody known is left out, of its collections too
    /// </summary>
    private void LeaveOutUnknownMonsters()
    {
        // an empty table leaves nothing out: the first map with a spawn line stops the start
        if (_serviceProvider.GetService<IMonsterManager>() is not { } monsters || monsters.GetMonsters() is { IsDefault: false, IsEmpty: true }) return;
        bool Known(uint id) => monsters.GetMonster(id) is not null;
        foreach (var group in _groups.Values.ToArray())
        {
            var unknown = group.Members.Select(m => m.Id).Prepend(group.Leader).Where(id => !Known(id)).Distinct().ToArray();
            if (unknown.Length == 0) continue;
            _logger.LogWarning("group.txt: group {Group} has {Numbers}, not in the monsters' table: left out", group.Id, string.Join(", ", unknown));
            var members = group.Members.Where(m => Known(m.Id)).ToImmutableArray();
            var leader = group.Leader;
            if (!Known(leader))
            {
                if (members.IsEmpty)
                {
                    _groups.Remove(group.Id);
                    LeftOut.Add((ESpawnPointType.GROUP, group.Id));
                    continue;
                }

                (leader, members) = (members[0].Id, members.RemoveAt(0));
            }

            _groups[group.Id] = new SpawnGroup { Id = group.Id, Name = group.Name, Leader = leader, Members = members };
        }

        if (LeftOut.Count == 0) return;
        foreach (var collection in _groupCollections.Values.ToArray())
        {
            var groups = collection.Groups.RemoveAll(g => LeftOut.Contains((ESpawnPointType.GROUP, g.Id)));
            if (groups.IsEmpty)
            {
                _groupCollections.Remove(collection.Id); // a pick among none would throw
                LeftOut.Add((ESpawnPointType.GROUP_COLLECTION, collection.Id));
            }
            else _groupCollections[collection.Id] = new SpawnGroupCollection { Id = collection.Id, Name = collection.Name, Groups = groups };
        }
    }

    private void LoadShops()
    {
        foreach (var shopDef in _shopProvider.Shops)
        {
            var shop = new Shop(_itemManager, _logger);

            _staticShops[shopDef.Monster] = shop;

            foreach (var item in shopDef.Items)
            {
                if (!_itemManager.TryGetItem(item.Item, out var itemData))
                {
                    _logger.LogWarning("Failed to load item info for item with ID {Id}", item.Item);
                    continue;
                }

                shop.AddItem(item.Item, item.Amount); // the price of the stack, from the item data
            }

            // a shop has no name of its own in the shop files: its button is the core's text, in the language of whoever clicks
            _serviceProvider.GetRequiredService<GameEventManager>().RegisterNpcClickEvent(shop.Name, shopDef.Monster, (player, npcVid) =>
            {
                shop.Open(player, npcVid);
                return Task.CompletedTask;
            }, label: string.IsNullOrWhiteSpace(shop.Name) ? Texts.Shops.ButtonName : null);
        }
    }

    private async Task LoadRemoteMapsAsync()
    {
        // the legacy keys first (channel 1 only, written by a process of the version before channels), then this channel's own: what both
        // say about a map, the newer wins
        var channel = Channel;
        var prefixes = channel.KeepsLegacyKeys ? new[] { "maps:", $"ch{channel.Id}:maps:" } : new[] { $"ch{channel.Id}:maps:" };
        foreach (var prefix in prefixes)
        {
            foreach (var key in await _cacheManager.KeysAsync(prefix + "*"))
            {
                if (_maps.TryGetValue(key[prefix.Length..], out var map) && map is RemoteMap remoteMap)
                    SetCore(remoteMap, await _cacheManager.GetAsync<string>(key), "available");
            }
        }

        _mapSubscriber = _cacheManager.Subscribe();
        _mapSubscriber.Register<string>(channel.MapsTopic, OnMapRegistered);
        if (channel.KeepsLegacyKeys) _mapSubscriber.Register<string>("maps", OnMapRegistered);
        _mapSubscriber.Listen();
    }

    private void OnMapRegistered(string mapDetails)
    {
        var data = mapDetails.Split(" ");
        if (data.Length != 2) return;
        if (_maps.TryGetValue(data[0], out var map) && map is RemoteMap remoteMap) SetCore(remoteMap, data[1], "now available");
    }

    private void SetCore(RemoteMap remoteMap, string address, string what)
    {
        if (Channel.BelongsToAnother(address))
        {
            _logger.LogWarning("Map {Name}: the core address '{Address}' is the entry of another channel, ignored", remoteMap.Name, address);
            return;
        }

        var parts = address.Split(":");
        if (parts.Length != 2 || !IPAddress.TryParse(parts[0], out var host) || !ushort.TryParse(parts[1], out var port))
        {
            _logger.LogWarning("Map {Name}: the core address '{Address}' is not host:port, ignored", remoteMap.Name, address);
            return;
        }

        remoteMap.Host = host;
        remoteMap.Port = port;
        _logger.LogDebug("Map {Name} is {What} at {Host}:{Port}", remoteMap.Name, what, remoteMap.Host, remoteMap.Port);
    }

    public void Update(TickContext ctx)
    {
        DrainPlayerInboxes();

        foreach (var map in _maps.Values)
        {
            map.Update(ctx);
        }

        if (!_finderLooked) (_finder, _finderLooked) = (_serviceProvider.GetService<PartyFinding.PartyFinder>(), true); // asked once: no finder is not asked again
        _finder?.Update();
        if (_copies.Count > 0) UpdateCopies(ctx);
        _tickAt = ctx.Timestamp;
        _elapsed = ctx.TotalElapsed;
        if (_places.Count > 0 || _placeLost.Count > 0) UpdatePlaces(ctx);
        DungeonGuards?.Update(ctx);
        // the keys of a dungeon: with nobody holding one this is the whole of it
        SweepKeys();
        (_matches ??= _serviceProvider.GetService<Matches.MatchManager>())?.Update(ctx.TotalElapsed);
        if (_copies.Count > 0) (_quiz ??= _serviceProvider.GetService<Quiz.QuizService>())?.Update();
        if (_copies.Count > 0) (_war ??= _serviceProvider.GetService<KingdomWar.KingdomWarService>())?.Update();
        if (_copies.Count > 0 || _weddings is { GiftsWait: true }) (_weddings ??= _serviceProvider.GetService<Marriages.MarriageService>())?.UpdateWeddings();
    }

    private Marriages.MarriageService? _weddings;
    private Quiz.QuizService? _quiz;
    private KingdomWar.KingdomWarService? _war;

    private DungeonManager? _dungeonManager;
    private bool _dungeonManagerLooked;

    /// <summary>The dungeons of the data folder, null where the server has none registered (a world of a test)</summary>
    private DungeonManager? DungeonGuards
    {
        get
        {
            if (_dungeonManagerLooked) return _dungeonManager;
            _dungeonManagerLooked = true;
            return _dungeonManager = _serviceProvider.GetService<DungeonManager>();
        }
    }

    private Matches.MatchManager? _matches;

    private PartyFinding.PartyFinder? _finder;
    private bool _finderLooked;

    /// <summary>The maps of this process</summary>
    internal IEnumerable<Map> LocalMaps => _maps.Values.OfType<Map>();

    private readonly List<Map> _copies = new(); // tick thread only

    /// <summary>With nobody holding a key this is one test</summary>
    internal void SweepKeys()
    {
        for (var i = KeyHolders.Count - 1; i >= 0; i--) KeyHolders[i].SweepKeys();
    }

    /// <summary>Who holds a key of a dungeon now: the world's and not a copy's, so that the sweep needs no living copy. Tick thread only</summary>
    internal List<PlayerEntity> KeyHolders { get; } = [];
    private int _copyNumber;
    private DungeonOptions? _dungeons;

    private DungeonOptions Dungeons =>
        _dungeons ??= _serviceProvider.GetService<IOptions<GameOptions>>()?.Value.Dungeons ?? new DungeonOptions();

    /// <summary>The copies of maps that exist now</summary>
    internal IReadOnlyList<Map> Copies => _copies;

    private const int WarCopies = 4; // three access grounds and the Holy Land

    /// <summary>
    /// A copy of the map of the world with this name, outside the grid (docs/design/dungeons/instances.md). Null: there is no such map here, it is
    /// another core's, or <c>Game:Dungeons:MaxCopies</c> copies exist. Only on the tick, and never while the copies are updated.
    /// </summary>
    internal Map? MakeCopy(string mapName, long owner = 0, bool arena = false, int? weddingCap = null, bool quiz = false, bool war = false,
        int? guildWarCap = null)
    {
        _simulation?.AssertTick();
        if (!_maps.TryGetValue(mapName, out var found) || found is not Map original) return null;
        var made = 0;
        foreach (var existing in _copies)
        {
            if (existing.ForArena == arena && existing.ForWedding == weddingCap is not null && existing.ForQuiz == quiz && existing.ForWar == war &&
                existing.ForGuildWar == guildWarCap is not null) made++;
        }

        if (made >= (guildWarCap ?? (war ? WarCopies : weddingCap ?? (arena ? Dungeons.MaxArenaCopies : Dungeons.MaxCopies)))) return null; // each kind has its own cap

        if (owner != 0 && WaitingOf(owner) >= Dungeons.MaxWaitingPerOwner) return null;
        var copy = Map.CopyOf(original, ++_copyNumber);
        (copy.Owner, copy.ForArena, copy.ForWedding, copy.ForQuiz, copy.ForWar) = (owner, arena, weddingCap is not null, quiz, war);
        copy.ForGuildWar = copy.Horses = guildWarCap is not null; // a war's copy takes horses
        _copies.Add(copy);
        if (copy.ForWedding || copy.ForQuiz) copy.FillWithPersons(original);
        return copy;
    }

    /// <summary>Copies of an owner (a party, for example) that no player has entered yet, and that are not closing</summary>
    private int WaitingOf(long owner)
    {
        var waiting = 0;
        foreach (var copy in _copies)
        {
            if (copy.Owner == owner && !copy.Closing && !copy.Entered) waiting++;
        }

        return waiting;
    }

    /// <summary>
    /// After the maps of the world: each copy runs; then the ones closing, or with nobody in them for too long, are emptied, run once more
    /// to take their entities out, and leave the list with none. Walked by index: a copy made meanwhile is only added at the end.
    /// </summary>
    private void UpdateCopies(TickContext ctx)
    {
        for (var i = 0; i < _copies.Count; i++) _copies[i].Update(ctx);

        var normalIdle = TimeSpan.FromSeconds(Math.Max(0, Dungeons.IdleSeconds));
        for (var i = _copies.Count - 1; i >= 0; i--)
        {
            var copy = _copies[i];
            if (!copy.Closing)
            {
                var idle = copy.IdleLimit ?? normalIdle;
                if (copy.PlayerCount > 0 || copy.PlaceCount > 0) copy.IdleSince = null; // a place is somebody on the way
                else if (copy.IdleSince is not { } since) copy.IdleSince = ctx.Timestamp;
                else if (ctx.Clock.ElapsedAt(ctx.Timestamp) - ctx.Clock.ElapsedAt(since) >= idle) copy.Closing = true;
            }

            if (!copy.Closing) continue;
            copy.Update(ctx); // what was queued to enter comes in, to go out with the rest
            ReleasePlaces(copy); // the players first: what they drop meets a copy that takes nothing
            copy.EmptyForClosing();
            copy.Update(ctx);
            if (copy.Entities.Count == 0) _copies.RemoveAt(i);
        }
    }

    /// <summary>
    /// S1-60 (ADR-001 step 1): first in the tick, the moves and placements the connections queued. Only the players
    /// with something queued are visited; one queued again meanwhile waits for the next tick, so a flood cannot hold
    /// the tick.
    /// </summary>
    private void DrainPlayerInboxes()
    {
        if (_simulation is null) return;

        // IsEmpty first: Count walks the queue's segments, too dear for every tick of an empty world (rule 5)
        var pending = _simulation.Pending;
        if (!pending.IsEmpty)
        {
            PlayersQueued.Record(pending.Count);
            var packets = 0;
#pragma warning disable CA2000 // the queue does not own the player: its connection disposes it
            for (var n = pending.Count; n > 0 && pending.TryDequeue(out var player); n--)
#pragma warning restore CA2000
            {
                _handlers ??= _serviceProvider.GetRequiredService<TickPacketHandlers>();
                packets += player.DrainInbox(_handlers);
            }

            PacketsQueued.Record(packets);
        }

        var posted = _simulation.Posted;
        if (posted.IsEmpty) return;

        WorkPosted.Record(posted.Count);
        if (_simulation.RunPosted(PostedBudget) is > 0 and var left) WorkPostedLeft.Record(left);
    }

    public IMap? GetMapAt(uint x, uint y)
    {
        var gridX = x / Map.MAP_UNIT;
        var gridY = y / Map.MAP_UNIT;

        return _world.Get(gridX, gridY);
    }

    public IMap? GetMapByName(string name)
    {
        return _maps.TryGetValue(name, out var map) ? map : null;
    }

    public ImmutableArray<IMap> FindMapsByName(string needle)
    {
        var list = new List<IMap>();
        foreach (var (name, map) in _maps)
        {
            if (name == needle)
            {
                list.Clear();
                list.Add(map);
                return [.. list];
            }

            if (name.Contains(needle, StringComparison.InvariantCultureIgnoreCase))
            {
                list.Add(map);
            }
        }

        return [.. list];
    }

    public CoreHost GetMapHost(int x, int y)
    {
        var map = GetMapAt((uint)x, (uint)y);
        if (map is null)
        {
            _logger.LogWarning("No available host for map at {X}|{Y}", x, y);
            return new CoreHost { Ip = IPAddress.None, Port = 0 };
        }

        if (map is RemoteMap remoteMap)
        {
            if (remoteMap.Host is null)
            {
                // the core of that map has not registered yet (or never will): refused as a place with no map
                _logger.LogWarning("No core has registered the map {MapName} yet", remoteMap.Name);
                return new CoreHost { Ip = IPAddress.None, Port = 0 };
            }

            return new CoreHost { Ip = remoteMap.Host, Port = remoteMap.Port };
        }

        var server = _serviceProvider.GetRequiredService<IServerBase>();
        return new CoreHost
        {
            Ip = server.AdvertisedIpAddress, // lazy because of dependency loop
            Port = server.Port
        };
    }

    public SpawnGroup? GetGroup(uint id)
    {
        if (!_groups.TryGetValue(id, out var value))
        {
            return null;
        }

        return value;
    }

    public SpawnGroup GetRandomGroup()
    {
        var span = new Span<uint>([0], 0, 1);
        _random.GetItems([.. _groups.Keys], span);

        return _groups[span[0]];
    }

    public SpawnGroupCollection? GetGroupCollection(uint id)
    {
        if (!_groupCollections.TryGetValue(id, out var value))
        {
            return null;
        }

        return value;
    }

    private IOnlyCopied? _onlyCopied;
    private bool _onlyCopiedAsked;

    /// <summary>Who knows which maps only exist to be copied, resolved once (every spawn asks)</summary>
    private IOnlyCopied? OnlyCopied
    {
        get
        {
            if (_onlyCopiedAsked) return _onlyCopied;
            _onlyCopied = _serviceProvider.GetService<IOnlyCopied>();
            _onlyCopiedAsked = true;
            return _onlyCopied;
        }
    }

    /// <summary>
    /// Saved on the base map of a dungeon, which only exists to be copied (a place that ended before the save, a restored backup): the exit of the
    /// dungeon, else the town of the map. Null when there is nowhere to send him. Staff walk where they want (the caller asks)
    /// </summary>
    private IMap? LeaveOnlyCopied(PlayerEntity stray, Map onBase)
    {
        if (OnlyCopied is not { } copied) return null;
        (int X, int Y)? to = copied.ExitOf(onBase.Name) is var (exitMap, exitX, exitY) && GetMapByName(exitMap) is { } exitOf
            ? ((int)exitOf.Position.X + exitX * 100, (int)exitOf.Position.Y + exitY * 100)
            : null;
        if (to is null && onBase.TownCoordinates is { } town)
        {
            var at = stray.Player.Empire switch { Pallasite.API.Game.Types.EEmpire.CHUNJO => town.Chunjo, Pallasite.API.Game.Types.EEmpire.JINNO => town.Jinno, _ => town.Shinsoo };
            to = ((int)at.X, (int)at.Y);
        }

        if (to is not { } point || GetMapAt((uint)point.X, (uint)point.Y) is not { } exit) return null;
        _logger.LogInformation("Player {PlayerName} was saved on {Map}, which only exists to be copied: sent to its exit", stray.Name, onBase.Name);
        stray.PlaceAt(point.X, point.Y);
        return exit;
    }

    /// <summary>Saved on a map that is not open: he goes to the start of his kingdom. Null when it has none (or it is closed too), and nothing changed</summary>
    private IMap? LeaveClosed(PlayerEntity early)
    {
        if (_serviceProvider.GetService<IOptions<GameOptions>>()?.Value.Empire.TryGetValue(early.Empire, out var town) != true ||
            GetMapAt(town.X, town.Y) is not { } home || !early.MayEnter(home.Name)) return null;
        _logger.LogInformation("Player {PlayerName} was saved on a map that is not open: he logs in at the start of his kingdom", early.Name);
        early.PlaceAt((int)town.X, (int)town.Y);
        return home;
    }


    public void SpawnEntity(IEntity e)
    {
        ArgumentNullException.ThrowIfNull(e);
        _simulation?.AssertTick();
        var map = e is MonsterEntity monster ? monster.HomeMap : GetMapAt((uint)e.PositionX, (uint)e.PositionY);
        var told = (e.PositionX, e.PositionY); // what the client of a player was told at the selection
        var toldMap = map;
        Place? place = null;
        if (e is PlayerEntity { LeftTheGame: false, PutAtEntry: { } put } lost && !_places.ContainsKey(lost.Player.Id))
        {
            // its place ended between the selection, which put it at the entry, and now: the entry is a point of a map of the world, so it goes to
            // the exit and not to the shared map where the entry is
            lost.PutAtEntry = null;
            lost.PlaceAt(put.Exit.X, put.Exit.Y);
            map = GetMapAt((uint)put.Exit.X, (uint)put.Exit.Y);
            _logger.LogInformation("Player {PlayerName}: the place ended before the spawn, back to the exit", lost.Name);
        }

        if (e is PlayerEntity { LeftTheGame: false } placed && _places.TryGetValue(placed.Player.Id, out place))
        {
            placed.PutAtEntry = null; // the place was there at the spawn: the mark did its work
            map = place.Map; // a character with a place comes in on the copy, whatever its position says
            if (place.Map.Closing)
            {
                // the copy closes: nobody comes in. The connection ends, and the next login is at the exit (every save wrote it)
                _logger.LogInformation("Player {PlayerName} came to a copy that closes: not spawned", placed.Name);
                placed.LeftTheGame = true;
                placed.Disconnect();
                return;
            }
        }

        if (e is PlayerEntity { LeftTheGame: false, Groups.Count: 0 } stray && place is null && map is Map onBase &&
            OnlyCopied is { } copied && copied.IsOnlyCopied(onBase.Name) && !copied.MayStay(stray, onBase.Name))
        {
            map = LeaveOnlyCopied(stray, onBase) ?? map;
        }

        if (map is null)
        {
            _logger.LogWarning("Could not spawn entity at ({X};{Y}) No Map found for this coordinate", e.PositionX,
                e.PositionY);
            return;
        }

        if (e is PlayerEntity { LeftTheGame: false } early && place is null && !early.MayEnter(map.Name))
        {
            // saved on a map that is not open: he logs in where a new character of his kingdom starts, or not at all
            if (LeaveClosed(early) is { } home)
            {
                map = home;
            }
            else
            {
                _logger.LogWarning("Player {PlayerName} was saved on {Map}, which is not open, and it has no town to send him to: not spawned", early.Name, map.Name);
                early.LeftTheGame = true;
                early.Disconnect();
                return;
            }
        }

        if (e is PlayerEntity refusedHere && _serviceProvider.GetService<Channels.MapClaims>() is { } claims && claims.IsLost(map.Name))
        {
            // another process took the claim of this map: two hold it, and this one takes nobody new until the claim is its own again
            if (claims.TryLogRefusal(map.Name, TimeProvider.System, out var refused))
                _logger.LogError("Map {Name} is held by another process of channel {Id}: nobody new is let in ({Count} refused since the last line, the last {Player})", map.Name, Channel.Id, refused, refusedHere.Name);
            refusedHere.LeftTheGame = true;
            refusedHere.Disconnect();
            return;
        }

        if (map is RemoteMap)
        {
            _logger.LogWarning("Cannot spawn entity on RemoteMap. This is not implemented yet");
            return;
        }

        if (place is { Watching: true }) (e as PlayerEntity)?.ArriveToWatchWar();

        var player = e as IPlayerEntity;
        if (player is PlayerEntity { LeftTheGame: true })
        {
            // the connection closed before the EnterGame ran: the logout ran first
            _logger.LogInformation("Player {PlayerName} logged out while entering the game: not spawned", player.Name);
            return;
        }

        if (player is not null)
        {
            if (!TryAddPlayer(player))
            {
                // S1-64: never two entities of one character. The one in the world has the live state: this one loaded
                // the database before that session saved, so it goes, unsaved (DespawnPlayerAsync). A
                // second login kicks the old session in auth, which saves it before the new one can load
                _logger.LogWarning("Player {PlayerName} is already in the game: second entry refused", player.Name);
                if (player is PlayerEntity refused) refused.LeftTheGame = true; // EnterGame stops here
                player.Disconnect();
                return;
            }

            if (player is PlayerEntity { LeftTheGame: true })
            {
                // the connection closed after the check above, before the player was added
                TryRemovePlayer(player);
                return;
            }

            _logger.LogInformation("Player {PlayerName} ({PlayerId}) joined the map {MapName}", player.Name,
                player.Vid, map.Name);
        }

        if (player is PlayerEntity spawned)
        {
            spawned.SpawnedOn = map;
            spawned.CopyPlace = place; // none: the character has none (any more)
            if (place is { Told: false })
            {
                place.Told = true;
                spawned.SendText(Texts.Dungeons.GroundLost);
            }
        }

        // who left the world where a guild building stands now does not appear inside its walls; he is told below, as any move since the selection
        // nor shut in among another guild's buildings
        if (e is PlayerEntity walled && map is Map built)
        {
            if (_serviceProvider.GetService<Lands.LandService>()?.OffAnotherPlot(built, walled) is var (offX, offY)) (walled.PositionX, walled.PositionY) = (offX, offY);
            if (built.InWall(walled.PositionX, walled.PositionY) &&
                (built.OutOfWalls(walled.PositionX, walled.PositionY) ?? walled.TownPointOn(built)) is var (freeX, freeY))
                (walled.PositionX, walled.PositionY) = (freeX, freeY);
        }
        map.SpawnEntity(e);
        (e as PlayerEntity)?.TellDungeon();
        if (place is not null && e is PlayerEntity) place.Entered = true; // from his first appearance every phase that ends counts for him, also while he is away
        if (e is PlayerEntity moved && (moved.PositionX, moved.PositionY) != told)
        {
            // moved between the selection and now (the map closed, the place ended): the client was told the old point. The same map: it is shown
            // again where it stands; another map: it is warped there (the save of the warp writes the destination)
            if (ReferenceEquals(toldMap, map)) moved.ShowAgain();
            else moved.Teleport(moved.PositionX, moved.PositionY);
        }

        if (player is not null)
        {
            NotifyParty(player, login: true);
            NotifyFriends(player, login: true);
            NotifyMarriage(player, login: true);
            NotifyGuild(player, login: true);
            NotifyGuildWars(player);
            // the features last: the party, the friends and the wars of the core do not wait for them
            _events.PlayerEntered.Raise(new(player));
            _serviceProvider.GetService<Lands.LandService>()?.Entered(player, map); // the plots of the map (docs/design/guilds/guild-land.md)
            (player as PlayerEntity)?.RaiseQuestEvent(new(QuestEventKind.Login));
            (player as PlayerEntity)?.SendQuestLetters();
        }
    }

    public void DespawnEntity(IEntity entity)
    {
        ArgumentNullException.ThrowIfNull(entity);
        _simulation?.AssertTick();
        var removed = entity is IPlayerEntity player && TryRemovePlayer(player);

        entity.Map?.DespawnEntity(entity);
        if (removed)
        {
            var left = (IPlayerEntity)entity;
            NotifyParty(left, login: false);
            NotifyFriends(left, login: false);
            NotifyMarriage(left, login: false);
            NotifyGuild(left, login: false);
            // no PlayerLeft: nothing was saved here, and the features are told that the save has ended
        }
    }

    /// <summary>
    /// On the tick (S1-60, S1-53): every way out of the game ends here (logout, lost connection, warp, kick), from
    /// any thread. The saves are awaited off the tick; the world is changed on it. A player leaves once: every caller
    /// gets the same task, which ends when the player is saved and out of the map. Awaited, never blocked on: it needs
    /// the tick to run.
    /// </summary>
    public Task DespawnPlayerAsync(IPlayerEntity player)
    {
        ArgumentNullException.ThrowIfNull(player);
        if (player is not PlayerEntity entity) return RunDespawnAsync(player);

        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
#pragma warning disable VSTHRD003 // started by the first caller, below
        if (Interlocked.CompareExchange(ref entity.Leaving, done.Task, null) is { } leaving) return leaving;
#pragma warning restore VSTHRD003

        _ = RunDespawnAsync(player).ContinueWith(static (t, d) => ((TaskCompletionSource)d!).TrySetFromTask(t), done,
            CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        return done.Task;
    }

    private Task RunDespawnAsync(IPlayerEntity player) => _simulation is null
        ? DespawnPlayerOnTheTickAsync(player)
        : _simulation.RunAsync(() => DespawnPlayerOnTheTickAsync(player));

    private async Task DespawnPlayerOnTheTickAsync(IPlayerEntity player)
    {
        _simulation?.AssertTick();
        if (player is PlayerEntity entity)
        {
            Quest.QuestTimers.CancelAll(entity); // a timer of his never fires for a player who is gone

            entity.ShowMood(entity.WorldSky()); // the music, night and snow of a wedding hall do not go with him
            entity.DismissHorse();
            entity.RidesThroughWarp = entity.WarpTo is not null && entity.MountVnum != 0;
            entity.GetOffHorse(); // before the save: the bars are written as they are now; a warp gets him on again where he arrives
            entity.LeftTheGame = true; // before any await: SpawnEntity checks it
            entity.LetKeysFall(); // before the save
            entity.CancelTrade(TradeEnd.Left); // not at the end: the save below can take a while, and the trade must not finish meanwhile
        }
        // not in the world: still loading, or a refused second entry. It has nothing newer than the database to save
        if (!TryRemovePlayer(player)) return;
        if (player is PlayerEntity { LeavesThisWorld: false }) SetOnTheWay(player.Player.Id);
        (player as PlayerEntity)?.RaiseQuestEvent(new(QuestEventKind.Logout)); // before the save; the callback does not wait

        try
        {
            // the one place for every way out: nobody answers pings for the session while a slow save runs
            try
            {
                await _cacheManager.HoldSessionDuringSaveAsync(player.Connection);
            }
            catch (Exception e)
            {
                // a cache that fails does not stop the save; one that hangs delays it until its timeout
                _logger.LogError(e, "Holding the session of {Name} failed", player.Name);
            }

            // every way out of the game passes here once (quit, logout, phase select, warp, kick, lost connection):
            // the session's play time is counted here, before the save, and not by each caller
            try
            {
                await player.CalculatePlayedTimeAsync();
            }
            catch (Exception e)
            {
                // the save below matters more than the play time
                _logger.LogError(e, "Counting the play time of {Name} failed", player.Name);
            }

            await player.OnDespawnAsync();
        }
        catch
        {
            // whoever asked for this stops at the exception: the session ends here, it has no player in the world
            player.Disconnect();
            throw;
        }
        finally
        {
            _simulation?.AssertTick();
            // Map is only set by the map's next update after the spawn: until then, the map it was spawned on,
            // whatever its position is by now
            (player.Map ?? (player is PlayerEntity { SpawnedOn: { } map }
                ? map
                : GetMapAt((uint)player.PositionX, (uint)player.PositionY)))?.DespawnEntity(player);
            NotifyParty(player, login: false);
            NotifyFriends(player, login: false);
            NotifyMarriage(player, login: false);
            NotifyGuild(player, login: false);
            _events.PlayerLeft.Raise(new(player.Player.Id, player.Name)); // the only place: after the save, once a stay
        }
    }

    public uint GenerateVid()
    {
        return Interlocked.Increment(ref _vid);
    }

    /// <summary>False when another entity of the same character is in the world</summary>
    private bool TryAddPlayer(IPlayerEntity e)
    {
        lock (_playersLock)
        {
            var added = _players.TryAdd(e.Name, e) || _players[e.Name] == e;
            if (added) _byPid[e.Player.Id] = e;
            if (added) _onTheWay.Remove(e.Player.Id);
            return added;
        }
    }

    /// <summary>
    /// Removes this exact instance: a refused second session (S1-64) must not remove the one in the game.
    /// False when it was already removed (despawn paths call this more than once).
    /// </summary>
    private bool TryRemovePlayer(IPlayerEntity e)
    {
        lock (_playersLock)
        {
            if (!_players.TryGetValue(e.Name, out var current) || current != e) return false;
            _players.Remove(e.Name);
            if (_byPid.TryGetValue(e.Player.Id, out var indexed) && indexed == e) _byPid.Remove(e.Player.Id);
            return true;
        }
    }

    /// <summary>
    /// Runs after the player is spawned or saved and despawned: a party failure must never stop either.
    /// </summary>
    /// <summary>The friends list (S2-61): the player's friends hear it came or went, and it hears them. Never throws.</summary>
    private void NotifyFriends(IPlayerEntity player, bool login)
    {
        try
        {
            var friends = _serviceProvider.GetService<Friends.FriendsManager>();
            if (friends is null) return;
            if (login) _ = EnterFriendsAsync(friends, player);
            else friends.Leave(player);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Friends update failed for player {PlayerId} on {Event}", player.Player.Id,
                login ? "login" : "logout");
        }
    }

    /// <summary>The pair of a player who enters is read, and dropped when he leaves (docs/design/social/marriage.md). Never throws.</summary>
    private void NotifyMarriage(IPlayerEntity player, bool login)
    {
        try
        {
            var marriages = _serviceProvider.GetService<Marriages.MarriageService>();
            if (marriages is null) return;
            if (login) _ = marriages.EnterAsync(player);
            else Marriages.MarriageService.Leave(player);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Marriage update failed for player {PlayerId} on {Event}", player.Player.Id, login ? "login" : "logout");
        }
    }

    /// <summary>The running guild wars and the war of the player's guild go to a player who enters (S2-32). Never throws.</summary>
    private void NotifyGuildWars(IPlayerEntity player)
    {
        try
        {
            _serviceProvider.GetService<GuildWars.GuildWarManager>()?.Enter(player);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Guild wars could not be sent to player {PlayerId}", player.Player.Id);
        }
    }

    private async Task EnterFriendsAsync(Friends.FriendsManager friends, IPlayerEntity player)
    {
        try
        {
            await friends.EnterAsync(player);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError(ex, "Friends of player {PlayerId} could not be sent", player.Player.Id);
        }
    }

    /// <summary>The members of his guild here hear he came or went; he has his own list from his entry. Who watches unseen is not told of.</summary>
    private void NotifyGuild(IPlayerEntity player, bool login)
    {
        if (player.Player.GuildId is not { } guild || player is PlayerEntity { StaffWatching: true }) return;
        foreach (var member in this.GetGuildMembers(guild))
        {
            if (member.Player.Id == player.Player.Id) continue;
            if (login) member.Connection.Send(new GuildMemberOnlinePacket { PlayerId = player.Player.Id });
            else member.Connection.Send(new GuildMemberOfflinePacket { PlayerId = player.Player.Id });
        }
    }

    private void NotifyParty(IPlayerEntity player, bool login)
    {
        try
        {
            if (login) PartyRules.OnLogin(player, _parties, this);
            else PartyRules.OnLogout(player, _parties, this);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Party update failed for player {PlayerId} on {Event}", player.Player.Id,
                login ? "login" : "logout");
        }
    }

    public IPlayerEntity? GetPlayer(string playerName)
    {
        if (string.IsNullOrWhiteSpace(playerName))
        {
            return null;
        }

        lock (_playersLock) return _players.TryGetValue(playerName, out var player) ? player : null;
    }

    public IList<IPlayerEntity> GetPlayers()
    {
        lock (_playersLock) return _players.Values.ToList();
    }

    public IPlayerEntity? GetPlayerById(uint playerId)
    {
        lock (_playersLock) return _players.Values.FirstOrDefault(x => x.Vid == playerId);
    }

    /// <summary>On the tick: the character left to load another map less than a minute ago and has not arrived</summary>
    internal bool IsOnTheWay(uint pid) => _onTheWay.TryGetValue(pid, out var until) && _elapsed < until;

    private void SetOnTheWay(uint pid)
    {
        // one who never arrives (he closed the game, or the map is elsewhere) falls here, at a later warp of anyone
        foreach (var (other, until) in _onTheWay)
        {
            if (_elapsed >= until) _onTheWay.Remove(other);
        }

        _onTheWay[pid] = _elapsed + LoadingWait;
    }

    public IPlayerEntity? GetPlayerByPid(uint pid)
    {
        lock (_playersLock)
        {
            // the index first; a character whose id was set after it entered (or that is not here) falls back to the scan
            if (_byPid.TryGetValue(pid, out var indexed) && indexed.Player.Id == pid) return indexed;
            foreach (var player in _players.Values) // not LINQ: its closure and enumerator allocated on every call
            {
                if (player.Player.Id == pid) return player;
            }

            return null;
        }
    }
}