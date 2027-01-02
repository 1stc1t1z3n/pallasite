using System.Runtime.InteropServices;
using System.Diagnostics.CodeAnalysis;
using System.Collections.Concurrent;
using System.Security.Cryptography;
using EnumsNET;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Core.Timekeeping;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Monsters;
using Pallasite.API.Game.World;
using Pallasite.Core.Event;
using Pallasite.Core.Utils;
using Pallasite.Game.Extensions;
using Pallasite.Game.Services;
using Pallasite.Game.World.Entities;

// using Pallasite.Core.API;


// the DI's Random: SecureRandom (crypto) in production, a seeded one in tests (S1-81)
#pragma warning disable CA5394
namespace Pallasite.Game.World;

public partial class Map : IMap, IMovementTerrain
{
    public const uint MAP_UNIT = 25600;
    private const int SPAWN_BASE_OFFSET = 5;
    public const int SPAWN_POSITION_MULTIPLIER = 100;
    private const int SPAWN_ROTATION_SLICE_DEGREES = 45;
    public string Name { get; private set; }
    public Coordinates Position { get; private set; }
    public uint UnitX => Position.X / MAP_UNIT;
    public uint UnitY => Position.Y / MAP_UNIT;
    public uint Width { get; private set; }
    public uint Height { get; private set; }
    public TownCoordinates? TownCoordinates { get; private set; }
    public ServerClock Clock => _server.Clock;

    public IWorld World => _world;
    public IReadOnlyCollection<IEntity> Entities => _entities;

    /// <summary>The same, to walk by index on the tick with no enumerator of an interface</summary>
    internal List<IEntity> EntityList => _entities;

    private readonly List<IEntity> _entities = new(); // in the order they entered: the order of the updates

    /// <summary>
    /// The entities the tick visits, by their <see cref="Entity.EntryNumber"/>: players, monsters that are awake, whoever moved. The
    /// others are in <see cref="_toWake"/> or wait for something to happen to them (<see cref="Entity.AtRest"/>)
    /// </summary>
    private readonly List<(long Number, IEntity Entity, Entity? Own)> _visits = new(); // Own: the same one, null if it is of another class
    private long _entries;
    private int _visiting = -1; // the place in _visits of the one whose turn it is; -1 out of the walk

    /// <summary>
    /// When the monsters asleep wake by themselves. An entry that no longer holds (woken before, gone) stays until its time and is
    /// dropped then (<see cref="MonsterEntity.ListedToWake"/>): a monster has one that counts
    /// </summary>
    private readonly PriorityQueue<MonsterEntity, ServerTimestamp> _toWake = new();

    /// <summary>How many times the tick has visited an entity of this map since it started</summary>
    internal long Visits { get; private set; }

    // the same entities by VID, for GetEntity; tick thread only, as the list
    private readonly Dictionary<uint, IEntity> _entitiesByVid = new();

    /// <summary>The persons (NPCs) of the map by their number: the first of each stays. The quest arrows look for the person they point at here, in one lookup, not in a walk of all the entities</summary>
    private readonly Dictionary<uint, MonsterEntity> _persons = new();

    /// <summary>The person with this number on this map, or null</summary>
    internal MonsterEntity? PersonOf(uint id) => _persons.GetValueOrDefault(id);

    /// <summary>
    /// The entities with a status (poison, fire, stun, slow) to count down: the tick walks only these, not the
    /// thousands that have none. They enter with their first status and leave with the last, at death or on leaving.
    /// </summary>
    private readonly List<Entity> _withStatus = new();
    private readonly List<MonsterEntity> _hurt = new(); // the monsters that lost life and may recover (MonsterEntity.RegenTick)
    private readonly QuadTree _quadTree;
    private readonly List<SpawnPoint> _spawnPoints = new();

    /// <summary>What the spawn files of the map put in it (the party finder lists its bosses)</summary>
    internal IReadOnlyList<SpawnPoint> SpawnPoints => _spawnPoints;

    /// <summary>The ground of the guild buildings of this map, by plot with its rectangle: no monster appears on it. Kept by the land service</summary>
    private readonly Dictionary<uint, ((int Left, int Top, int Right, int Bottom) Area, Dictionary<uint, Lands.Footprint> Buildings)> _built = [];

    internal void Cover(uint plot, (int Left, int Top, int Right, int Bottom) area, uint building, Lands.Footprint ground)
    {
        if (!_built.TryGetValue(plot, out var on)) _built[plot] = on = (area, []);
        on.Buildings[building] = ground;
    }

    internal void Uncover(uint plot, uint building)
    {
        if (_built.TryGetValue(plot, out var on) && on.Buildings.Remove(building) && on.Buildings.Count == 0) _built.Remove(plot);
    }

    private bool IsBuiltOn(int x, int y)
    {
        if (_built.Count == 0) return false;
        foreach (var (area, buildings) in _built.Values)
        {
            if (x < area.Left || x > area.Right || y < area.Top || y > area.Bottom) continue; // a plot's buildings lie inside it
            foreach (var ground in buildings.Values)
            {
                if (ground.Holds(x, y)) return true;
            }
        }

        return false;
    }

    /// <summary>Spawn tries that found no free ground since it was last reset (the tick is the only writer)</summary>
    private int _spawnFailures;
    private bool _populating;

    /// <summary>
    /// The respawn times that follow the share of the map that stands (<see cref="RespawnOptions"/>): the lowest factor, or 0 when it is off
    /// here. A copy has the same rule and its own counters
    /// </summary>
    private readonly double _dynamicMinFactor;

    /// <summary>The classic respawn (<see cref="RespawnOptions.Classic"/>): on a map, not on the copy of a dungeon</summary>
    private readonly bool _classic;
    private readonly int _maxLeaderless;
    private readonly bool _spreadClocks;

    /// <summary>The monsters that count and stand now, and the most that have stood at once (the map when it is full). Changed on the tick</summary>
    private int _standing, _full;
    private const int AROUND_LEADER = 5; // in the units of a spawn point: the missing members are put this close to the leader first
    private static readonly TimeSpan NoGroundLogEvery = TimeSpan.FromHours(1);

    private static readonly System.Diagnostics.Metrics.UpDownCounter<int> NoGroundPoints =
        GameServer.Meter.CreateUpDownCounter<int>("SpawnPointsWithoutGround",
            description: "Spawn points that are empty because no free ground was found for them");

    /// <summary>The events of this map that spawn again (a group, its missing members): cancelled when a copy closes</summary>
    private HashSet<long>? _spawnEvents;

    private readonly List<IEntity> _nearby = new();
    private readonly List<IEntity> _remove = new();

    /// <summary>
    /// The marks of <see cref="UpdateView"/>, two for each view worked out: an entity it found has the first
    /// (<see cref="Entity.ViewMark"/>), one found and already in view the second. An integer compare in place of a set
    /// (a hash, an add and a remove for each of 2,040); nothing is left from one view to the next. One count for every
    /// map (an entity keeps its mark when it changes maps), atomic for the worlds of the tests that tick side by side
    /// </summary>
    private static long s_viewMark;

    /// <summary>
    /// A walker's view is worked out again once he is this far from where it last was, when he stops, and whenever the
    /// server puts him somewhere: not on every tick of a walk. Against what stands, a view is at most this much late at
    /// its border; between two walkers, up to three times (each is up to this far from where his own was)
    /// </summary>
    internal const int ViewRefreshDistance = 100;
    private readonly ConcurrentQueue<IEntity> _pendingRemovals = new();
    private readonly ConcurrentQueue<IEntity> _pendingSpawns = new();
    private readonly IMonsterManager _monsterManager;
    private readonly IAnimationManager _animationManager;
    private readonly ICacheManager _cacheManager;
    private readonly IWorld _world;
    private readonly ILogger _logger;
    private readonly EventSystem _events;
    private readonly TimeSpan _ownershipTime;
    private const int DESTROY_TRIES = 10;
    private static readonly TimeSpan MinRespawnRetry = TimeSpan.FromSeconds(1);
    private readonly ISpawnPointProvider _spawnPointProvider;
    private readonly IMapAttributeProvider _attributeProvider;
    private readonly IDropProvider _dropProvider;

    private readonly RepeatedErrors<string> _entityErrors = new(); // tick thread only
    private readonly IServerBase _server;
    private readonly IServiceProvider _serviceProvider;

    /// <summary>What the map was made with: lives as long as the server, not as a scope</summary>
    internal IServiceProvider Services => _serviceProvider;
    private readonly Random _random;
    private IMapAttributeSet? _attributes;

    /// <summary>0 for a map of the world; the number of a copy (<see cref="CopyOf"/>), for the logs</summary>
    internal int Number { get; }

    internal bool IsCopy => Number != 0;

    /// <summary>A copy that is closing: it takes no more entities and leaves the world when it has none</summary>
    internal bool Closing { get; set; }

    /// <summary>Closing or already emptied: nothing new stands up on it</summary>
    internal bool Going => Closing || _emptied;

    /// <summary>What the dungeon that made this copy asks of it (null: nothing, as every normal map)</summary>
    internal ICopyRules? Rules { get; set; }

    /// <summary>Puts a group of group.txt (its leader and members, who wake together) near (x, y); what could be put, none when the group is unknown</summary>
    internal List<MonsterEntity> SpawnGroupMonsters(uint groupId, int x, int y)
    {
        var put = new List<MonsterEntity>();
        if (_world.GetGroup(groupId) is not { } group) return put;
        var instance = new MonsterGroup(); // no spawn point: it does not respawn
        var point = new SpawnPoint { Type = ESpawnPointType.MONSTER, X = x, Y = y };
        foreach (var id in group.Members.Select(m => m.Id).Prepend(group.Leader))
        {
            if (!TrySpawnMonster(id, point, out var monster)) continue;
            monster.Group = instance;
            instance.Monsters.Add(monster);
            put.Add(monster);
        }

        return put;
    }

    /// <summary>Puts a monster of this vnum near (x, y), in units of 100 from the corner of the map, on free ground; null when there is none</summary>
    internal MonsterEntity? SpawnMonster(uint vnum, int x, int y) =>
        TrySpawnMonster(vnum, new SpawnPoint { Type = ESpawnPointType.MONSTER, X = x, Y = y }, out var monster) ? monster : null;

    /// <summary>
    /// Whether a monster put at (x, y) (corner of the map, units of 100) can find free ground: a cell of the square its draw covers
    /// that is not blocked, an object or no-PvP ground
    /// </summary>
    internal bool HasFreeGroundNear(int x, int y)
    {
        for (var dx = -SPAWN_BASE_OFFSET; dx < SPAWN_BASE_OFFSET; dx++)
        {
            for (var dy = -SPAWN_BASE_OFFSET; dy < SPAWN_BASE_OFFSET; dy++)
            {
                var (px, py) = ((int)Position.X + (x + dx) * SPAWN_POSITION_MULTIPLIER, (int)Position.Y + (y + dy) * SPAWN_POSITION_MULTIPLIER);
                if (IsPositionInside(px, py) && !IsAttr(new Coordinates((uint)px, (uint)py), EMapAttributes.BLOCK | EMapAttributes.OBJECT | EMapAttributes.NON_PVP)) return true;
            }
        }

        return false;
    }

    /// <summary>A point at most <paramref name="range"/> units each way from (x, y) that one can stand on; (x, y) itself when a few draws find none</summary>
    internal (int X, int Y) FreeGroundAround(int x, int y, int range, Random dice)
    {
        for (var i = 0; i < 5; i++)
        {
            var (px, py) = (x + dice.Next(-range, range + 1), y + dice.Next(-range, range + 1));
            if (IsPositionInside(px, py) && !IsAttr(new Coordinates((uint)px, (uint)py), EMapAttributes.BLOCK | EMapAttributes.OBJECT)) return (px, py);
        }

        return (x, y);
    }

    /// <summary>Players on this map, counted when they enter and leave: the tick must not walk the entities to know it</summary>
    internal int PlayerCount { get; private set; }

    /// <summary>Places on this copy (<see cref="World.Enter"/>): characters that are in it or on their way</summary>
    internal int PlaceCount { get; set; }

    /// <summary>A copy of the arena: it counts against <c>Game:Dungeons:MaxArenaCopies</c> and not against the dungeons' <c>MaxCopies</c></summary>
    internal bool ForArena { get; set; }

    /// <summary>A copy that takes horses (a dungeon whose file does not refuse them). A copy of the arena or of a wedding never does</summary>
    internal bool Horses { get; set; }

    /// <summary>A horse may be ridden and called here: on every map of the world, and in a copy that takes them</summary>
    internal bool TakesHorses => !IsCopy || Horses;

    /// <summary>A copy of a wedding (it counts in its own cap)</summary>
    internal bool ForWedding { get; set; }

    /// <summary>A copy of the quiz map</summary>
    internal bool ForQuiz { get; set; }

    /// <summary>A ground of the kingdom war</summary>
    internal bool ForWar { get; set; }

    /// <summary>A copy for a war between two guilds (docs/design/guilds/guild-war-maps.md), with its own cap</summary>
    internal bool ForGuildWar { get; set; }

    /// <summary>What the couple switched on in this wedding hall</summary>
    internal Pallasite.Game.Marriages.WeddingMood Mood { get; set; }

    /// <summary>Who asked for this copy (a party, for example); 0: nobody. Copies of one owner that wait for their first player are limited</summary>
    internal long Owner { get; set; }

    /// <summary>A player has been in this copy at least once</summary>
    internal bool Entered { get; private set; }

    /// <summary>How long this copy may stand empty before it closes, instead of <c>Game:Dungeons:IdleSeconds</c> (a dungeon copy: short)</summary>
    internal TimeSpan? IdleLimit { get; set; }

    /// <summary>Since when a copy has no player (null: it has one, or it was not looked at yet)</summary>
    internal ServerTimestamp? IdleSince { get; set; }

    private bool _emptied;

    /// <summary>The open portals of this map: a few, looked at for each player that moved</summary>
    private readonly List<Portal> _portals = new();

    /// <summary>
    /// A copy of <paramref name="original"/> (docs/design/dungeons/instances.md): the same name, position, size and terrain (the same read-only
    /// object), its own entities, view and queues. It reads no file, takes no spawn point by itself (<see cref="FillWithPersons"/>), writes nothing to the cache and adds no
    /// gauge. The town of a copy is empty.
    /// </summary>
    private Map(Map original, int number)
    {
        _monsterManager = original._monsterManager;
        _animationManager = original._animationManager;
        _cacheManager = original._cacheManager;
        _world = original._world;
        _logger = original._logger;
        _spawnPointProvider = original._spawnPointProvider;
        _attributeProvider = original._attributeProvider;
        _dropProvider = original._dropProvider;
        _server = original._server;
        _serviceProvider = original._serviceProvider;
        _random = original._random;
        Simulation = original.Simulation;
        _events = original._events;
        _ownershipTime = original._ownershipTime;
        _dynamicMinFactor = original._dynamicMinFactor;
        (_classic, _maxLeaderless, _spreadClocks) = (original._classic, original._maxLeaderless, original._spreadClocks); // for a copy that keeps the regen clocks
        Name = original.Name;
        Position = original.Position;
        Width = original.Width;
        Height = original.Height;
        _attributes = original._attributes;
        Number = number;
        _quadTree = new QuadTree((int)Position.X, (int)Position.Y, (int)(Width * MAP_UNIT), (int)(Height * MAP_UNIT), 20);
    }

    internal static Map CopyOf(Map original, int number)
    {
        ArgumentNullException.ThrowIfNull(original);
        return new Map(original, number);
    }

    /// <summary>
    /// Closing a copy: everything that is not a player goes through <see cref="DespawnEntity"/>, which cancels the timers of the items on
    /// the ground. Once.
    /// </summary>
    internal void EmptyForClosing()
    {
        if (_emptied) return;
        _emptied = true;
        StopSpawning();
        foreach (var entity in _entities)
        {
            if (entity is not IPlayerEntity) DespawnEntity(entity);
        }
    }

    public Map(IMonsterManager monsterManager, IAnimationManager animationManager, ICacheManager cacheManager,
        IWorld world, ILogger logger, ISpawnPointProvider spawnPointProvider,
        IMapAttributeProvider attributeProvider, IDropProvider dropProvider,
        IServerBase server, string name, Coordinates position, uint width, uint height,
        TownCoordinates? townCoordinates, IServiceProvider serviceProvider)
    {
        _monsterManager = monsterManager;
        _animationManager = animationManager;
        _cacheManager = cacheManager;
        _world = world;
        _logger = logger;
        _spawnPointProvider = spawnPointProvider;
        _attributeProvider = attributeProvider;
        _dropProvider = dropProvider;
        _server = server;
        _serviceProvider = serviceProvider;
        _random = serviceProvider.GetService<Random>() ?? SecureRandom.Instance;
        Simulation = serviceProvider.GetService<SimulationThread>();
        _events = serviceProvider.GetRequiredService<EventSystem>();
        _ownershipTime = TimeSpan.FromSeconds(Math.Max(0,
            (serviceProvider.GetService<IOptions<GameOptions>>()?.Value.Drops ?? new DropOptions()).OwnershipSeconds));
        Name = name;
        Position = position;
        Width = width;
        Height = height;
        var respawn = serviceProvider.GetService<IOptions<GameOptions>>()?.Value.Respawn ?? new RespawnOptions();
        (_classic, _maxLeaderless, _spreadClocks) = (respawn.Classic, respawn.MaxLeaderlessGroups, respawn.SpreadClocks);
        _dynamicMinFactor = _classic ? 0 : DynamicFactor(respawn, name); // the classic clock ignores the dynamic respawn
        if (_classic && (respawn.Dynamic || respawn.DynamicMaps.Values.Any(m => m.Enabled == true)) && Interlocked.Exchange(ref _classicWarned, 1) == 0)
        {
            _logger.LogWarning("Game:Respawn:Classic is on: the dynamic respawn (Game:Respawn:Dynamic, DynamicMaps) is ignored");
        }

        TownCoordinates = townCoordinates is not null
            ? new TownCoordinates
            {
                Jinno = Position + townCoordinates.Jinno * SPAWN_POSITION_MULTIPLIER,
                Chunjo = Position + townCoordinates.Chunjo * SPAWN_POSITION_MULTIPLIER,
                Shinsoo = Position + townCoordinates.Shinsoo * SPAWN_POSITION_MULTIPLIER,
                Common = Position + townCoordinates.Common * SPAWN_POSITION_MULTIPLIER
            }
            : null;

        _quadTree = new QuadTree((int)position.X, (int)position.Y, (int)(width * MAP_UNIT),
            (int)(height * MAP_UNIT), 20);
    }

    /// <summary>The tick of this map's entities, for the debug checks (<see cref="SimulationThread.AssertTick"/>)</summary>
    internal SimulationThread? Simulation { get; }

    /// <summary>What the entity gauge of each name reads: the last map of that name</summary>
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, Map> Counted = new();

    // one gauge for each name: a gauge is never removed, and one that reads its own map would keep it, with its world, for ever
    private static void CountEntities(Map map)
    {
        var name = map.Name;
        if (Counted.TryAdd(name, map))
        {
            GameServer.Meter.CreateObservableGauge($"Map:{name}:EntityCount", () => Counted[name].Entities.Count);
        }
        else
        {
            Counted[name] = map;
        }
    }

    public async Task InitializeAsync()
    {
        // here and not in the constructor: only the maps of the world run this
        CountEntities(this);
        _logger.LogDebug("Load map {Name} at {Position} (size {Width}x{Height})", Name, Position, Width, Height);

        var channel = _serviceProvider.GetService<Channels.ChannelInfo>() ?? Channels.ChannelInfo.Default;
        var core = $"{_server.AdvertisedIpAddress}:{_server.Port}";
        if (_serviceProvider.GetService<Channels.MapClaims>() is { } claims) await claims.ClaimAsync(channel, Name);
        await _cacheManager.SetAsync(channel.MapKey(Name), core);
        await _cacheManager.PublishAsync(channel.MapsTopic, $"{Name} {core}");
        if (channel.KeepsLegacyKeys)
        {
            // for a process of the version before channels, which reads only these (a rolling upgrade)
            await _cacheManager.SetAsync($"maps:{Name}", core);
            await _cacheManager.PublishAsync("maps", $"{Name} {core}");
        }

        _serviceProvider.GetService<Lands.LandService>()?.Cover(this); // before the first monsters appear
        var loadAttributesTask = _attributeProvider.GetAttributesAsync(Name, Position, Width, Height);
        var loadSpawnPointsTask = _spawnPointProvider.GetSpawnPointsForMapAsync(Name);

        await Task.WhenAll(loadAttributesTask, loadSpawnPointsTask);

        _attributes = await loadAttributesTask;
        _spawnPoints.AddRange(await loadSpawnPointsTask);
        LeaveOutUnknownSpawns();
        CheckTownPoints();

        _logger.LogDebug("Loaded {SpawnPointsCount} spawn points for map {MapName}", _spawnPoints.Count, Name);

        NoteNothingWithoutExperience();

        Populate();
    }

    /// <summary>
    /// A spawn line of a monster, group or collection number that does not exist is said once and left out for good (copies take what is left).
    /// With no monsters' table at all the start stops instead: leaving every line out would start a server with no monsters
    /// </summary>
    private void LeaveOutUnknownSpawns()
    {
        if (_spawnPoints.Count > 0 && _monsterManager.GetMonsters() is { IsDefault: false, IsEmpty: true })
            throw new FatalLoadException($"Map {Name} has spawn lines, and the monsters' table (mob_proto) is empty or missing");

        var unknown = _spawnPoints.Where(p => p.Type == ESpawnPointType.MONSTER).Select(p => p.Monster).Distinct()
            .Where(id => _monsterManager.GetMonster(id) is null).ToHashSet();
        if (unknown.Count > 0)
        {
            var lines = _spawnPoints.RemoveAll(p => p.Type == ESpawnPointType.MONSTER && unknown.Contains(p.Monster));
            _logger.LogWarning("Map {Map}: {Numbers} of its spawn files is not in the monsters' table: {Lines} lines left out", Name, string.Join(", ", unknown), lines);
        }

        bool Missing(SpawnPoint p) => p.Type switch
        {
            ESpawnPointType.GROUP => _world.GetGroup(p.Monster) is null,
            ESpawnPointType.GROUP_COLLECTION => _world.GetGroupCollection(p.Monster) is null,
            _ => false,
        };
        var leftOut = (_world as World)?.LeftOut;
        foreach (var wrong in _spawnPoints.Where(Missing).GroupBy(p => (p.Type, p.Monster)))
        {
            if (leftOut?.Contains(wrong.Key) == true) continue; // group.txt was told of it already
            _logger.LogWarning("Map {Map}: {Kind} {Number} of its spawn files does not exist: {Lines} lines left out", Name,
                wrong.Key.Type == ESpawnPointType.GROUP ? "group" : "group collection", wrong.Key.Monster, wrong.Count());
        }

        _spawnPoints.RemoveAll(Missing);
    }

    /// <summary>
    /// A copy whose monsters are the map's own: the places the world's map loaded from its regen files, with the same count and clock. Nothing is
    /// read again. Only on the tick
    /// </summary>
    internal void FillAsTheMap(Map original)
    {
        ArgumentNullException.ThrowIfNull(original);
        _ownRegen = true;
        _spawnPoints.AddRange(original._spawnPoints.Select(p => p.Fresh()));
        Populate();
    }

    /// <summary>
    /// The persons of the map's own spawn files, with no monsters and no stones: what a hall (a wedding, the quiz) has. Nothing is read again.
    /// Only on the tick
    /// </summary>
    internal void FillWithPersons(Map original)
    {
        ArgumentNullException.ThrowIfNull(original);
        _spawnPoints.AddRange(original._spawnPoints
            .Where(p => p.Type == ESpawnPointType.MONSTER && _monsterManager.GetMonster(p.Monster)?.Type == EEntityType.NPC)
            .Select(p => p.Fresh()));
        Populate();
    }

    /// <summary>A copy that keeps the clocks of the regen files, as a map of the world does</summary>
    private bool _ownRegen;

    private void Populate()
    {
        _spawnFailures = 0;
        _populating = true;
        foreach (var spawnPoint in _spawnPoints)
        {
            if (spawnPoint.MaxAmount <= 1)
            {
                SpawnGroup(new MonsterGroup { SpawnPoint = spawnPoint });
                continue;
            }

            var line = spawnPoint.Line = new MonsterGroup[spawnPoint.MaxAmount];
            for (var i = 0; i < line.Length; i++)
            {
                SpawnGroup(line[i] = new MonsterGroup { SpawnPoint = spawnPoint });
            }
        }

        _populating = false;
        if (_classic && (Number == 0 || _ownRegen)) StartClassicClocks();
        if (_spawnFailures > 0)
        {
            _logger.LogWarning("Map {Map}: {Failed} of {Points} spawn points found no free ground; they are tried again after their respawn time", Name, _spawnFailures, _spawnPoints.Count);
        }
    }

    private static int _experienceNoted;

    /// <summary>
    /// With <c>Game:Drops:NothingWithoutExperience</c> on, says once (for the process) how many monsters and metins with drops of their own have no
    /// experience, so an operator sees what he would lose
    /// </summary>
    private void NoteNothingWithoutExperience()
    {
        if (_serviceProvider.GetService<IOptions<GameOptions>>()?.Value.Drops.NothingWithoutExperience != true) return;
        if (Interlocked.Exchange(ref _experienceNoted, 1) == 1) return;
        var monsters = _monsterManager.GetMonsters();
        var count = monsters.IsDefault ? 0 : monsters.Count(m => m.Experience == 0 && m.Type is EEntityType.MONSTER or EEntityType.STONE &&
            (_dropProvider.GetMonsterDropsForMob(m.Id) is not null || _dropProvider.GetDropItemsGroupForMob(m.Id) is not null));
        _logger.LogWarning("Game:Drops:NothingWithoutExperience is on: {Count} monsters with drops of their own have no experience and will drop nothing (quest items and dungeon copies excepted)", count);
    }

    /// <summary>How many ticks this map has run: "once in a tick" rules (the push) count with it</summary>
    internal long Ticks { get; private set; }

    /// <summary>
    /// A town point on blocked ground or outside the map is named once, with its map, and takes the nearest one that serves;
    /// with none that serves the map has no town point and a player restarts where he died
    /// </summary>
    internal void CheckTownPoints()
    {
        if (TownCoordinates is not { } town) return;
        var points = new (string Name, Coordinates At)[]
        {
            ("Common", town.Common), ("Shinsoo", town.Shinsoo), ("Chunjo", town.Chunjo), ("Jinno", town.Jinno)
        };
        bool Serves(Coordinates c) => IsPositionInside((int)c.X, (int)c.Y) && !IsAttr(c, EMapAttributes.BLOCK | EMapAttributes.OBJECT);
        var good = points.Where(p => Serves(p.At)).Select(p => p.At).ToArray();
        if (good.Length == points.Length) return;

        if (good.Length == 0)
        {
            _logger.LogError("Map {Map}: no town point is on walkable ground; a player restarts where he died", Name);
            TownCoordinates = null;
            return;
        }

        Coordinates Nearest(Coordinates c) => good.MinBy(g =>
        {
            var dx = (long)g.X - c.X;
            var dy = (long)g.Y - c.Y;
            return dx * dx + dy * dy;
        });

        foreach (var (name, _) in points.Where(p => !Serves(p.At)))
        {
            _logger.LogWarning("Map {Map}: the {Empire} town point is on blocked ground or outside the map; it takes the nearest one that serves", Name, name);
        }

        TownCoordinates = new TownCoordinates
        {
            Common = Serves(town.Common) ? town.Common : Nearest(town.Common),
            Shinsoo = Serves(town.Shinsoo) ? town.Shinsoo : Nearest(town.Shinsoo),
            Chunjo = Serves(town.Chunjo) ? town.Chunjo : Nearest(town.Chunjo),
            Jinno = Serves(town.Jinno) ? town.Jinno : Nearest(town.Jinno)
        };
    }

    public void Update(TickContext ctx)
    {
        Ticks++;
        while (_pendingSpawns.TryDequeue(out var entity))
        {
            try
            {
                Enter(entity, ctx);
            }
            catch (Exception e)
            {
                // off the map, never half on it
                LogEntityError(e, entity, "entry");
                _quadTree.Remove(entity);
                if (entity is IPlayerEntity player)
                {
                    // the end of the connection saves the character and takes it out of the world
                    try
                    {
                        player.Disconnect();
                    }
                    catch (Exception failed)
                    {
                        LogEntityError(failed, entity, "disconnect");
                    }
                }
                else
                {
                    // as any other that leaves, in the loop below: its group spawns again, its timers stop
                    if (entity is MonsterEntity { Group: { } group }) group.EntryFailed = true;
                    entity.Map = this;
                    DespawnEntity(entity);
                }
            }
        }

        if (Ticks == 1 && !IsCopy) BuildMarks();

        while (_pendingRemovals.TryDequeue(out var entity))
        {
            // ponytail: a scan (microseconds with 4000 entities), and only when one leaves; it keeps the order
            if (_entities.Remove(entity) && entity is IPlayerEntity and not PlayerEntity { Invisible: true }) PlayerCount--;
            if (_portals.Count > 0 && entity is MonsterEntity gone) RemovePortal(gone);
            // the one place every way out goes through: a monster that leaves alive was never killed, and a copy must not go on waiting for it
            if (entity is MonsterEntity { Dead: false } vanished) Rules?.Gone(vanished);
            if (entity is Entity { StatusListed: true } withStatus)
            {
                _withStatus.Remove(withStatus);
                withStatus.StatusListed = false;
            }

            if (entity is MonsterEntity { HurtListed: true } hurtOne)
            {
                _hurt.Remove(hurtOne);
                hurtOne.HurtListed = false;
            }

            if (_entitiesByVid.TryGetValue(entity.Vid, out var known) && known == entity)
                _entitiesByVid.Remove(entity.Vid);
            if (entity is MonsterEntity person && _persons.TryGetValue(person.Proto.Id, out var listed) && listed == person)
                _persons.Remove(person.Proto.Id);
            if (entity is GroundItem groundItem)
            {
                _events.CancelEvent(groundItem.DestroyEventId);
                _events.CancelEvent(groundItem.OwnershipEventId);
            }

            // each step on its own: a failed OnDespawn must not skip the Dispose (the player's scope), and the
            // cleanup below still has to run, or the entity stays in the quad tree and nearby lists
            try
            {
                entity.OnDespawn();
            }
            catch (Exception e)
            {
                LogEntityError(e, entity, "despawn");
            }

            try
            {
                if (entity is IDisposable dis)
                {
                    dis.Dispose();
                }
            }
            catch (Exception e)
            {
                LogEntityError(e, entity, "dispose");
            }

            // Remove this entity from all nearby entities
            foreach (var e in entity.NearbyEntities)
            {
                RemoveFromView(e, entity);
            }

            // Remove map from the entity
            entity.Map = null;
            StopVisiting(entity);

            // Remove entity from the quad tree
            _quadTree.Remove(entity);
        }

        // backwards: one that is done leaves by taking the place of the last, without skipping any
        for (var i = _withStatus.Count - 1; i >= 0; i--)
        {
            var entity = _withStatus[i];
            try
            {
                if (entity.StatusActive) entity.UpdateStatus(ctx);
            }
            catch (Exception e)
            {
                LogEntityError(e, entity, "status");
                entity.ClearStatus(); // or it fails again every tick
            }

            if (entity.StatusActive) continue;
            _withStatus[i] = _withStatus[^1];
            _withStatus.RemoveAt(_withStatus.Count - 1);
            entity.StatusListed = false;
        }

        // backwards, as above: only the hurt ones are looked at, a map full of whole monsters costs nothing here
        for (var i = _hurt.Count - 1; i >= 0; i--)
        {
            var hurt = _hurt[i];
            bool keep;
            try
            {
                keep = hurt.RegenTick(ctx);
            }
            catch (Exception e)
            {
                LogEntityError(e, hurt, "regeneration");
                keep = false; // or it fails again every tick
            }

            if (keep) continue;
            _hurt[i] = _hurt[^1];
            _hurt.RemoveAt(_hurt.Count - 1);
            hurt.HurtListed = false;
        }

        WakeTheDue(ctx);
        var resting = false;
        var visits = 0;
        // by index: a visit may wake another monster, which joins the list at its place (Visit)
        for (_visiting = 0; _visiting < _visits.Count; _visiting++)
        {
            // read in place: List's indexer copies the whole entry, on every visit. Taken again each turn, a visit may grow the list
            ref readonly var visit = ref CollectionsMarshal.AsSpan(_visits)[_visiting];
            var (entity, own) = (visit.Entity, visit.Own);
            visits++;
            var step = "update";
            try
            {
                if (own is not null) own.Update(ctx);
                else entity.Update(ctx);
                if (own is not null ? own.PositionChanged : entity.PositionChanged)
                {
                    step = "move";
                    entity.PositionChanged = false;
                    UpdateView(entity);
                }

                if (own is { MayRest: true, AtRest: true }) resting = true;
            }
            catch (Exception e)
            {
                // one broken entity must not stop the rest of the map (and the maps after it) every tick
                LogEntityError(e, entity, step);
                // or what a failed move left in them goes to the view of the next one that moves
                _nearby.Clear();
                _remove.Clear();
            }
        }

        _visiting = -1;
        Visits += visits;
        if (resting) LetRest();
    }

    /// <summary>The tick visits <paramref name="entity"/> again. In a walk of the list, one that entered after the entity of the turn still has its visit in this tick</summary>
    internal void Visit(Entity entity)
    {
        Simulation?.AssertTick();
        if (entity.Visited || entity.EntryNumber == 0) return; // 0: not in the map, whatever its Map says; the tick never updates (nor saves) such a one
        entity.Visited = true;
        int from = 0, to = _visits.Count;
        while (from < to)
        {
            var middle = (from + to) / 2;
            if (_visits[middle].Number < entity.EntryNumber) from = middle + 1;
            else to = middle;
        }

        // ponytail: moves what is after it (400 awake of 4000: some ns). 4000 that wake in one tick, which nothing does, took 1 ms in their
        // order of entry, 8 in any order and 14 backwards (measured). If something ever does: mark them and sort once
        _visits.Insert(from, (entity.EntryNumber, entity, entity));
        if (from <= _visiting) _visiting++;
    }

    private void StopVisiting(IEntity gone)
    {
        if (gone is Entity left)
        {
            left.EntryNumber = 0;
            if (!left.Visited) return;
        }

        for (var i = _visits.Count - 1; i >= 0; i--)
        {
            if (!ReferenceEquals(_visits[i].Entity, gone)) continue;
            _visits.RemoveAt(i);
            break;
        }

        if (gone is Entity entity) entity.Visited = false;
    }

    /// <summary>
    /// The monsters whose time to wake came. With no player on the map, one that would only take a random step sleeps on, out of the queue,
    /// until a player comes (<see cref="Enter"/>); one that stands away from its place still walks back
    /// </summary>
    private void WakeTheDue(TickContext ctx)
    {
        if (_wanderAgain)
        {
            _wanderAgain = false;
            WanderAgain(ctx);
        }

        while (_toWake.TryPeek(out var monster, out var at) && at <= ctx.Timestamp)
        {
            _toWake.Dequeue();
            if (!ReferenceEquals(monster.Map, this) || monster.ListedToWake != at) continue;
            monster.ListedToWake = default;
            if (!monster.Asleep) continue;
            if (monster.AsleepUntil > ctx.Timestamp) ListToWake(monster);
            else if (PlayerCount > 0 || !monster.OnlyWanders) Visit(monster);
        }
    }

    private void ListToWake(MonsterEntity monster)
    {
        if (monster.ListedToWake != default && monster.ListedToWake <= monster.AsleepUntil) return; // looked at then, and listed again
        monster.ListedToWake = monster.AsleepUntil;
        _toWake.Enqueue(monster, monster.AsleepUntil);
    }

    /// <summary>Those at rest leave the visits, the others keep their order</summary>
    private void LetRest()
    {
        var kept = 0;
        for (var i = 0; i < _visits.Count; i++)
        {
            if (_visits[i].Own is not { AtRest: true } resting)
            {
                _visits[kept++] = _visits[i];
                continue;
            }

            resting.Visited = false;
            if (resting is MonsterEntity { Asleep: true } monster) ListToWake(monster);
        }

        _visits.RemoveRange(kept, _visits.Count - kept);
    }

    /// <summary>An entity of this map got its first status: the tick counts it down from now on</summary>
    internal void WatchStatus(Entity entity)
    {
        if (entity.StatusListed) return;
        entity.StatusListed = true;
        _withStatus.Add(entity);
    }

    /// <summary>A monster of this map lost life: the tick looks at it until it is whole, dead or cannot recover</summary>
    internal void WatchHurt(MonsterEntity monster)
    {
        if (monster.HurtListed) return;
        monster.HurtListed = true;
        _hurt.Add(monster);
    }

    private void Enter(IEntity entity, TickContext ctx)
    {
        if (!_quadTree.Insert(entity)) return;
        if (entity is Entity placed) (placed.ViewX, placed.ViewY) = (placed.PositionX, placed.PositionY); // its view is built here

        // Add this entity to all entities nearby
        var nearby = new List<IEntity>();
        EEntityType? filter = null;
        if (entity.Type != EEntityType.PLAYER)
        {
            // if we aren't a player only players are relevant for nearby
            filter = EEntityType.PLAYER;
        }

        _quadTree.QueryAround(nearby, entity.PositionX, entity.PositionY, Entity.VIEW_DISTANCE, filter);
        var born = entity is MonsterEntity { Proto: var proto } newcomer && (EEntityType)proto.Type is EEntityType.MONSTER or EEntityType.STONE
            ? newcomer
            : null;
        born?.Birth(now: true); // an entity enters its map once, when it is made
        foreach (var e in nearby)
        {
            if (e == entity) continue;
            AddToViews(entity, e);
        }

        born?.Birth(now: false);

        // the world is whole by now (every map and its ground), so a portal knows if its destination exists
        if (entity is MonsterEntity monster && Portal.Open(monster, this, _serviceProvider, _logger) is { } portal)
        {
            RemovePortal(monster); // the same one placed again: once in the list
            _portals.Add(portal);
        }

        if (entity is PlayerEntity arriving) arriving.EnterAt(PortalUnder(arriving));

        _entities.Add(entity);
        _visits.Add((++_entries, entity, entity as Entity)); // the last to enter: its place is the end
        if (entity is Entity listed) (listed.EntryNumber, listed.Visited) = (_entries, true);
        if (entity is IPlayerEntity)
        {
            if (entity is not PlayerEntity { Invisible: true } && ++PlayerCount == 1) WanderAgain(ctx);
            Entered = true;
        }
        if (entity is Entity { StatusActive: true } burning) WatchStatus(burning); // a status put on before it entered
        if (entity is MonsterEntity { Proto.Type: EEntityType.NPC } npc) _persons.TryAdd(npc.Proto.Id, npc);
        _entitiesByVid.TryAdd(entity.Vid, entity); // World.GenerateVid never repeats one; if it did, the first stays
        entity.Map = this;
    }

    private bool _wanderAgain;

    /// <summary>A player of this map began (<paramref name="on"/>) or ended watching: one who watches is not counted</summary>
    internal void Watched(bool on)
    {
        if (on) PlayerCount--;
        else if (++PlayerCount == 1) _wanderAgain = true;
    }

    /// <summary>The first player of the map: the monsters that slept on without him take their random steps again</summary>
    private void WanderAgain(TickContext ctx)
    {
        foreach (var entity in _entities)
        {
            if (entity is not MonsterEntity { Asleep: true } monster || monster.ListedToWake != default) continue;
            monster.WanderAgain(ctx);
            ListToWake(monster);
        }
    }

    /// <summary>
    /// Puts an entity that is not a player at another place of this map in one step: out of the view of those who saw it, into the view of
    /// those who see the new place (so one who sees both gets it removed and shown again). Tick
    /// </summary>
    internal void Relocate(Entity entity, int x, int y)
    {
        foreach (var e in entity.NearbyEntities.ToArray())
        {
            RemoveFromView(e, entity);
            RemoveFromView(entity, e);
        }

        entity.Move(x, y);
        entity.PositionChanged = false;
        (entity.ViewX, entity.ViewY) = (x, y);
        _quadTree.UpdatePosition(entity);
        var near = new List<IEntity>();
        _quadTree.QueryAround(near, x, y, Entity.VIEW_DISTANCE, EEntityType.PLAYER);
        foreach (var e in near)
        {
            if (e != entity) AddToViews(entity, e);
        }
    }

    private void UpdateView(IEntity entity)
    {
        // Update position in our quad tree (used for faster nearby look up)
        _quadTree.UpdatePosition(entity);

        if (entity.Type != EEntityType.PLAYER) return;

        // the portals and the ground under him on every tick; his view only every ViewRefreshDistance of a walk
        var mover = (Entity)entity;
        long dx = mover.PositionX - mover.ViewX, dy = mover.PositionY - mover.ViewY;
        if (mover.State != EEntityState.MOVING || dx * dx + dy * dy >= (long)ViewRefreshDistance * ViewRefreshDistance)
        {
            RefreshView(mover);
        }

        (entity as PlayerEntity)?.StepOn(PortalUnder(entity)); // last: it may move the player or take it out of the world
    }

    /// <summary>Who the player sees, worked out again where he is: both sides of each pair change together</summary>
    private void RefreshView(Entity entity)
    {
        (entity.ViewX, entity.ViewY) = (entity.PositionX, entity.PositionY);

        // what a move that threw half way (a LookAt) left in the lists; the marks of it never match the new ones
        _nearby.Clear();
        _remove.Clear();
        var found = Interlocked.Add(ref s_viewMark, 2);
        var kept = found + 1;

        // Update entities nearby
        _quadTree.QueryAround(_nearby, entity.PositionX, entity.PositionY, Entity.VIEW_DISTANCE);
        foreach (var e in _nearby) ((Entity)e).ViewMark = found;

        // Check nearby entities and mark all entities which are too far away now
        foreach (var e in entity.NearbyEntities)
        {
            var other = (Entity)e;
            // already in view: not added again below
            if (other.ViewMark == found)
            {
                other.ViewMark = kept;
                // still in view: an aggressive monster with nobody to fight, which only sees what enters its view,
                // notices the player coming close (LookAt only sets its target: nothing here changes the list walked)
                if (e is MonsterEntity { MightTakeSomebody: true } monster) monster.LookAt(entity);
            }
            else
            {
                // If it wasn't in our temporary list it is no longer in view
                _remove.Add(e);
            }
        }

        // Remove previously marked entities on both sides
        foreach (var e in _remove)
        {
            RemoveFromView(e, entity);
            RemoveFromView(entity, e);
        }

        // Add new nearby entities on both sides, in the order they were found
        foreach (var e in _nearby)
        {
            if (e == entity || ((Entity)e).ViewMark != found)
            {
                continue; // do not add ourself, nor who was in view already
            }

            AddToViews(e, entity);
        }

        // Clear our temporary lists
        _nearby.Clear();
        _remove.Clear();
    }

    private void RemovePortal(MonsterEntity gone)
    {
        for (var i = _portals.Count - 1; i >= 0; i--)
        {
            if (_portals[i].Stands == gone) _portals.RemoveAt(i);
        }
    }

    /// <summary>Whether a point is on a portal or within <paramref name="margin"/> units of its edge</summary>
    internal bool IsNearPortal(int x, int y, int margin)
    {
        foreach (var portal in _portals)
        {
            long dx = x - portal.Stands.PositionX, dy = y - portal.Stands.PositionY, reach = portal.Radius + margin; // where it stands, not where it leads
            if (dx * dx + dy * dy <= reach * reach) return true;
        }

        return false;
    }

    private Portal? PortalUnder(IEntity player)
    {
        foreach (var portal in _portals)
        {
            if (portal.Contains(player.PositionX, player.PositionY)) return portal;
        }

        return null;
    }

    /// <summary>
    /// Both see each other, or neither does: if one cannot be shown to the other, this pair is left out and logged,
    /// and both stay on the map with the rest of their view. The next move of the player in the pair tries it again.
    /// </summary>
    private void AddToViews(IEntity a, IEntity b)
    {
        try
        {
            a.AddNearbyEntity(b);
            b.AddNearbyEntity(a);
        }
        catch (Exception e)
        {
            LogEntityError(e, a, "view", b);
            RemoveFromView(a, b);
            RemoveFromView(b, a);
        }
    }

    /// <summary>The list loses the entity before anything can fail: at worst a client keeps showing it</summary>
    private void RemoveFromView(IEntity viewer, IEntity entity)
    {
        try
        {
            viewer.RemoveNearbyEntity(entity);
        }
        catch (Exception e)
        {
            LogEntityError(e, viewer, "view removal", entity);
        }
    }

    /// <param name="step">The steps are limited apart: one that fails on every tick does not hide another's error</param>
    private void LogEntityError(Exception e, IEntity entity, string step, IEntity? other = null)
    {
        if (!_entityErrors.ShouldLog(step, out var suppressed)) return;
        _logger.LogError(e,
            "Entity {Entity} (vid {Vid}) failed in {Step} on map {Map}, other entity {Other} (vid {OtherVid}) ({Suppressed} more since the last log)",
            entity, entity.Vid, step, Name, other, other?.Vid, suppressed);
    }

    /// <summary>The lowest factor of this map, or 0 when its respawn times stay those of the files</summary>
    internal static double DynamicFactor(RespawnOptions options, string map)
    {
        options.DynamicMaps.TryGetValue(map, out var own);
        return (own?.Enabled ?? options.Dynamic) ? own?.MinFactor ?? options.MinFactor : 0;
    }

    /// <summary>
    /// A monster joins its group. A monster counts for the share of the map that stands (until its whole group is gone) when it is a monster (not an NPC, a portal, a
    /// metin or a boss, whatever its rank says); the most that stood at once is the map when it is full
    /// </summary>
    internal void Join(MonsterGroup group, MonsterEntity monster)
    {
        group.Monsters.Add(monster);
        monster.Group = group;
        if (_dynamicMinFactor == 0 || monster.IsStone || monster.IsBoss || (EEntityType)monster.Proto.Type != EEntityType.MONSTER) return;
        group.Counted = true;
        group.CountedMembers++;
        if (++_standing > _full) _full = _standing;
    }

    /// <summary>
    /// The last monster of a group is gone (<see cref="MonsterEntity.OnDespawn"/>): all that it counted leave together. A member that dies
    /// before the last one changes nothing, so whoever kills all but one of many groups does not make the map look thin
    /// </summary>
    internal void Left(MonsterGroup group)
    {
        _standing = Math.Max(0, _standing - group.CountedMembers);
        group.CountedMembers = 0;
    }

    /// <summary>The time a group that died takes to come back: the time of its point times the share of the map that stands, not under the lowest factor</summary>
    internal TimeSpan RespawnAfter(MonsterGroup group, SpawnPoint spawnPoint)
    {
        var time = TimeSpan.FromSeconds(spawnPoint.RespawnTime);
        if (_dynamicMinFactor == 0 || !group.Counted || _full <= 0) return time;
        var share = Math.Clamp((double)_standing / _full, _dynamicMinFactor, 1.0);
        return share >= 1.0 ? time : TimeSpan.FromSeconds(spawnPoint.RespawnTime * share);
    }

    private static int _classicWarned;

    /// <summary>The place has a clock of its own (<see cref="RespawnOptions.Classic"/>): it fills what is missing every <c>time</c> seconds, so a group does not come back by itself</summary>
    internal bool UsesClassicClock(SpawnPoint? spawnPoint) => _classic && (Number == 0 || _ownRegen) && spawnPoint is { RespawnTime: > 0 };

    /// <summary>
    /// A clock for each place with a time: every <c>time</c> seconds from its own start. The starts are within 16 s of the map's start, or each a
    /// random moment of its own time with <see cref="RespawnOptions.SpreadClocks"/>
    /// </summary>
    private void StartClassicClocks()
    {
        foreach (var spawnPoint in _spawnPoints)
        {
            if (spawnPoint.RespawnTime <= 0) continue;
            var period = TimeSpan.FromSeconds(spawnPoint.RespawnTime);
            var first = _spreadClocks
                ? TimeSpan.FromMilliseconds(Math.Max(MinRespawnRetry.TotalMilliseconds, _random.NextDouble() * period.TotalMilliseconds))
                : period + TimeSpan.FromMilliseconds(_random.NextDouble() * ClassicStartSpread.TotalMilliseconds);
            var point = spawnPoint;
            var largest = LargestGroup(point);
            _spawnEvents ??= [];
            _spawnEvents.Add(_events.EnqueueEvent(() =>
            {
                ClassicTurn(point, largest);
                return period;
            }, first));
        }
    }

    private static readonly TimeSpan ClassicStartSpread = TimeSpan.FromSeconds(16);

    /// <summary>How many monsters the biggest group of a place has (the leader and its members): what the limit of leaderless monsters counts in</summary>
    private int LargestGroup(SpawnPoint spawnPoint)
    {
        int Size(uint id) => _world.GetGroup(id) is { } g ? g.Members.Length + 1 : 1;
        return spawnPoint.Type switch
        {
            ESpawnPointType.GROUP => Size(spawnPoint.Monster),
            ESpawnPointType.GROUP_COLLECTION => _world.GetGroupCollection(spawnPoint.Monster) is { } c && c.Groups.Length > 0
                ? c.Groups.Max(x => Size(x.Id)) : 1,
            _ => 1,
        };
    }

    /// <summary>
    /// A turn of a place's clock. What is missing is a group whose leader's body is gone (or no group at all): it joins the leaderless ones of
    /// the place, and all that is missing comes back, unless the leaderless monsters number the limit of the place's largest groups or more
    /// </summary>
    private void ClassicTurn(SpawnPoint spawnPoint, int largest)
    {
        if (_emptied) return;
        if (spawnPoint.Line is not { } line)
        {
            var current = spawnPoint.CurrentGroup;
            if (current is not null)
            {
                if (Stands(current)) return; // nothing is missing
                KeepLeaderless(spawnPoint, current);
            }

            if (!LeaderlessFull(spawnPoint, largest)) SpawnGroup(new MonsterGroup { SpawnPoint = spawnPoint });
            return;
        }

        // every group that lost its leader counts against the limit before any comes back
        var missing = false;
        foreach (var group in line)
        {
            if (Stands(group)) continue;
            KeepLeaderless(spawnPoint, group);
            missing = true;
        }

        if (!missing || LeaderlessFull(spawnPoint, largest)) return;
        for (var i = 0; i < line.Length; i++)
        {
            if (!Stands(line[i])) SpawnGroup(line[i] = new MonsterGroup { SpawnPoint = spawnPoint });
        }
    }

    private static bool Stands(MonsterGroup group) => group.Monsters.Count > 0 && !group.LeaderGone;

    private static void KeepLeaderless(SpawnPoint spawnPoint, MonsterGroup group)
    {
        if (group.Monsters.Count > 0 && spawnPoint.Leaderless?.Contains(group) != true) (spawnPoint.Leaderless ??= []).Add(group);
    }

    private bool LeaderlessFull(SpawnPoint spawnPoint, int largest)
    {
        var left = 0;
        if (spawnPoint.Leaderless is { } leaderless)
        {
            leaderless.RemoveAll(g => g.Monsters.Count == 0);
            foreach (var g in leaderless) left += g.Monsters.Count;
        }

        return left >= (_maxLeaderless > 0 ? Math.Min(_maxLeaderless, RespawnOptions.LeaderlessCeiling) : RespawnOptions.LeaderlessCeiling) * largest;
    }

    private void SpawnGroup(MonsterGroup groupInstance)
    {
        var spawnPoint = groupInstance.SpawnPoint;

        if (spawnPoint is null) return;

        CancelMembersRetry(groupInstance); // the group starts over: what was missing is part of it again
        groupInstance.Counted = false;
        groupInstance.CountedMembers = 0;
        var failures = _spawnFailures;
        SpawnGroupCore(groupInstance, spawnPoint);
        // nothing of it stands (a single monster or a leader found no ground): it is tried again after its respawn time, not only at the next start
        if (groupInstance.Monsters.Count == 0 && _spawnFailures != failures)
        {
            groupInstance.EntryFailed = true;
            NoteNoGround(spawnPoint);
            EnqueueGroupRespawn(groupInstance);
        }
        else if (groupInstance.Monsters.Count > 0)
        {
            ClearNoGround(spawnPoint);
        }
    }

    /// <summary>A point that is not full for want of ground counts once, and says so once an hour at most (the line has the point, not the try)</summary>
    private void NoteNoGround(SpawnPoint spawnPoint)
    {
        if (!spawnPoint.NoGround)
        {
            spawnPoint.NoGround = true;
            NoGroundPoints.Add(1);
        }

        var now = Clock.ElapsedAt(Clock.Now);
        if (now < spawnPoint.NextNoGroundLog) return;
        spawnPoint.NextNoGroundLog = now + NoGroundLogEvery;
        if (_populating) return; // the start has its one line for the map (InitializeAsync); the point speaks after an hour
        _logger.LogWarning("Map {Map}: the spawn point at {X}|{Y} (monster or group {Monster}) found no free ground and is not full; it is tried again after its respawn time",
            Name, spawnPoint.X, spawnPoint.Y, spawnPoint.Monster);
    }

    private static void ClearNoGround(SpawnPoint spawnPoint)
    {
        if (!spawnPoint.NoGround) return;
        spawnPoint.NoGround = false;
        spawnPoint.NextNoGroundLog = TimeSpan.Zero;
        NoGroundPoints.Add(-1);
    }

    private void CancelMembersRetry(MonsterGroup group)
    {
        group.MissingMembers = null;
        if (group.MembersEventId == 0) return;
        _events.CancelEvent(group.MembersEventId);
        _spawnEvents?.Remove(group.MembersEventId);
        group.MembersEventId = 0;
    }

    /// <summary>
    /// The members of a group that found no ground, tried again after the time of its point (at least a second): around the leader
    /// first, then at the point. It only adds to the group that stands, so a point never has two groups; with nobody of it left the
    /// whole group comes back with its own respawn, and this stops.
    /// </summary>
    private void RetryMissingMembers(MonsterGroup group)
    {
        var missing = group.MissingMembers;
        group.MembersEventId = 0;
        if (missing is null || missing.Count == 0 || group.SpawnPoint is not { } spawnPoint || group.Monsters.Count == 0)
        {
            group.MissingMembers = null;
            return;
        }

        var leader = group.Monsters[0];
        for (var i = missing.Count - 1; i >= 0; i--)
        {
            if (!TrySpawnMonster(missing[i], spawnPoint, out var monster, leader)) continue;
            Join(group, monster);
            missing.RemoveAt(i);
        }

        if (missing.Count == 0) group.MissingMembers = null;
        else ScheduleMembersRetry(group, spawnPoint);
    }

    private void ScheduleMembersRetry(MonsterGroup group, SpawnPoint spawnPoint)
    {
        if (_emptied) return; // a closed copy keeps no timer
        var wait = TimeSpan.FromSeconds(spawnPoint.RespawnTime);
        if (wait < MinRespawnRetry) wait = MinRespawnRetry;
        var id = 0L;
        id = _events.EnqueueEvent(() =>
        {
            RetryMissingMembers(group);
            _spawnEvents?.Remove(id); // when it returns: one that threw is tried again, and can still be cancelled
            return TimeSpan.Zero;
        }, wait);
        group.MembersEventId = id;
        (_spawnEvents ??= []).Add(id);
    }

    private void SpawnGroupCore(MonsterGroup groupInstance, SpawnPoint spawnPoint)
    {

        switch (spawnPoint.Type)
        {
            case ESpawnPointType.GROUP_COLLECTION:
                var groupCollection = _world.GetGroupCollection(spawnPoint.Monster);
                if (groupCollection is not null)
                {
                    var index = _random.Next(0, groupCollection.Groups.Length);
                    var collectionGroup = groupCollection.Groups[index];
                    var group = _world.GetGroup(collectionGroup.Id);
                    if (group is not null)
                    {
                        // a uniform pick: the weight column of group_group.txt is read and ignored
                        SpawnGroup(groupInstance, spawnPoint, group);
                    }
                }

                break;
            case ESpawnPointType.GROUP:
            {
                var group = _world.GetGroup(spawnPoint.Monster);
                if (group is not null)
                {
                    SpawnGroup(groupInstance, spawnPoint, group);
                }

                break;
            }
            case ESpawnPointType.MONSTER:
            {
                if (!TrySpawnMonster(spawnPoint.Monster, spawnPoint, out var monster))
                    break;

                spawnPoint.CurrentGroup = groupInstance;
                groupInstance.Leader = monster;
                Join(groupInstance, monster);

                break;
            }
            default:
                _logger.LogWarning("Unknown spawn point type: {SpawnPointType}", spawnPoint.Type);
                break;
        }
    }

    private void SpawnGroup(MonsterGroup groupInstance, SpawnPoint spawnPoint, SpawnGroup group)
    {
        spawnPoint.CurrentGroup = groupInstance;

        if (!TrySpawnMonster(group.Leader, spawnPoint, out var leader))
            return;
        groupInstance.Leader = leader;
        Join(groupInstance, leader);

        foreach (var member in group.Members)
        {
            // around the leader first, then at the point; one that finds none is tried again later, never skipped for ever
            if (!TrySpawnMonster(member.Id, spawnPoint, out var monster, leader))
            {
                (groupInstance.MissingMembers ??= []).Add(member.Id);
                continue;
            }

            Join(groupInstance, monster);
        }

        if (groupInstance.MissingMembers is { Count: > 0 }) ScheduleMembersRetry(groupInstance, spawnPoint);
    }

    /// <summary>
    /// Finds ground for a monster before it exists: up to 16 draws inside the spawn point, each asked of this map (the monster has no map
    /// until the tick lets it in, so it cannot be asked). Nothing is allocated on a try (one monster object per call, whatever the tries).
    /// NPCs, warps and gotos take the first draw; metins and monsters need ground that is free of block, object and no-PvP flags.
    /// </summary>
    internal bool TrySpawnMonster(uint id, SpawnPoint spawnPoint, [NotNullWhen(true)] out MonsterEntity? monster, MonsterEntity? around = null)
    {
        monster = null;
        var candidate = new MonsterEntity(_monsterManager, _dropProvider, _animationManager, _serviceProvider, this, _logger, id, 0, 0);
        var ignoreAttrCheck = (EEntityType)candidate.Proto.Type is EEntityType.NPC or EEntityType.WARP or EEntityType.GOTO;
        var noMove = (candidate.Proto.AiFlag & EAiFlags.NO_MOVE) == EAiFlags.NO_MOVE;

        const int MAX_SPAWN_ATTEMPTS = 16;
        var x = 0;
        var y = 0;
        var found = false;
        for (var attempt = 0; attempt < MAX_SPAWN_ATTEMPTS && !found; attempt++)
        {
            if (around is not null && attempt < MAX_SPAWN_ATTEMPTS / 2)
            {
                // the first half of the tries: next to the leader (a member that cannot stand at the point still stands with its group)
                x = around.PositionX + RandomizeWithinRange(0, AROUND_LEADER) * SPAWN_POSITION_MULTIPLIER;
                y = around.PositionY + RandomizeWithinRange(0, AROUND_LEADER) * SPAWN_POSITION_MULTIPLIER;
            }
            else
            {
                var baseX = RandomizeWithinRange(spawnPoint.X, spawnPoint.RangeX);
                var baseY = RandomizeWithinRange(spawnPoint.Y, spawnPoint.RangeY);

                if (!noMove)
                {
                    baseX = RandomizeWithinRange(baseX, SPAWN_BASE_OFFSET);
                    baseY = RandomizeWithinRange(baseY, SPAWN_BASE_OFFSET);
                }

                x = (int)Position.X + baseX * SPAWN_POSITION_MULTIPLIER;
                y = (int)Position.Y + baseY * SPAWN_POSITION_MULTIPLIER;
            }

            found = ignoreAttrCheck || (IsPositionInside(x, y) &&
                                        !IsAttr(new Coordinates((uint)x, (uint)y), EMapAttributes.BLOCK | EMapAttributes.OBJECT | EMapAttributes.NON_PVP) &&
                                        !IsBuiltOn(x, y));
        }

        if (!found)
        {
            _spawnFailures++; // one line per map at the start, see InitializeAsync
            return false;
        }

        monster = candidate;
        monster.PositionX = x;
        monster.PositionY = y;
        // the file gives a direction (1 south to 8 south west, as 0 is "none"); south is 0 degrees, so "no direction" is not told by the angle
        var faced = noMove && spawnPoint.Direction is >= ESpawnPointDirection.SOUTH and <= ESpawnPointDirection.SOUTH_WEST;
        if (faced) monster.Rotation = SPAWN_ROTATION_SLICE_DEGREES * ((int)spawnPoint.Direction - 1);
        else if (monster.Rotation == 0) monster.Rotation = _random.Next(0, 360);

        _world.SpawnEntity(monster);
        return true;

        int RandomizeWithinRange(int value, int range)
        {
            return range == 0 ? value : value + _random.Next(-range, range);
        }
    }

    /// <summary>An NPC at exactly this point of the world (no free ground looked for); null when the realm's data has no such vnum</summary>
    internal MonsterEntity? SpawnAt(uint vnum, int x, int y)
    {
        if (_monsterManager.GetMonster(vnum) is null) return null;
        var npc = new MonsterEntity(_monsterManager, _dropProvider, _animationManager, _serviceProvider, this, _logger, vnum, x, y);
        _world.SpawnEntity(npc);
        return npc;
    }

    /// <summary>A monster at the very place of <paramref name="dead"/>, in its group (and its leader if it was), set up by <paramref name="before"/> it enters</summary>
    internal void SpawnInPlaceOf(uint id, MonsterEntity dead, Action<MonsterEntity> before)
    {
        var next = new MonsterEntity(_monsterManager, _dropProvider, _animationManager, _serviceProvider, this, _logger, id,
            dead.PositionX, dead.PositionY, dead.Rotation);
        if (dead.Group is { } group)
        {
            next.Group = group;
            group.Monsters.Add(next);
            if (ReferenceEquals(group.Leader, dead)) group.Leader = next;
        }

        // who called the dead one called this one too: a kill of it counts, and pays the stone, as one of the dead one would
        (next.Called, next.CalledBy) = (dead.Called, dead.CalledBy);
        before(next);
        _world.SpawnEntity(next);
    }

    /// <summary>
    /// What would spawn again stops: the events of the groups and of their missing members are cancelled and the points that were empty
    /// for want of ground no longer count. Called when a copy closes, so nothing keeps a closed copy alive.
    /// </summary>
    internal void StopSpawning()
    {
        if (_spawnEvents is not null)
        {
            foreach (var id in _spawnEvents) _events.CancelEvent(id);
            _spawnEvents = null;
        }

        foreach (var spawnPoint in _spawnPoints) ClearNoGround(spawnPoint);
    }

    public void EnqueueGroupRespawn(MonsterGroup group)
    {
        ArgumentNullException.ThrowIfNull(group);
        if (UsesClassicClock(group.SpawnPoint)) return; // the clock of its place fills it
        if (group.SpawnPoint is null || _emptied) return; // a closed copy keeps no timer: its last monster leaves a tick after it stopped

        var respawnTime = TimeSpan.FromSeconds(group.SpawnPoint.RespawnTime);
        var retryTime = respawnTime > MinRespawnRetry ? respawnTime : MinRespawnRetry;
        // an entry that always fails, at a point with no respawn time, would come back and fail on every tick; one that failed keeps its time
        var firstTime = group.EntryFailed ? retryTime : RespawnAfter(group, group.SpawnPoint);
        group.EntryFailed = false;
        var id = 0L;
        id = _events.EnqueueEvent(() =>
        {
            // a try that failed halfway: the ones it did spawn bring the group back when they die
            if (group.Monsters.Count == 0) SpawnGroup(group);
            _spawnEvents?.Remove(id); // when it returns: one that threw is tried again, and can still be cancelled
            return TimeSpan.Zero;
        }, firstTime, retryAfter: retryTime);
        (_spawnEvents ??= []).Add(id);
    }

    public bool IsPositionInside(int x, int y)
    {
        return x >= Position.X && x < Position.X + Width * MAP_UNIT && y >= Position.Y &&
               y < Position.Y + Height * MAP_UNIT;
    }

    internal bool IsAttr(Coordinates coords, EMapAttributes flags)
    {
        // the walls of guild buildings count as objects of the map, on this map only; a map with none pays one null check
        if (_walled is { } walled && (flags & EMapAttributes.OBJECT) != 0 && walled.Contains(WallCell((int)coords.X, (int)coords.Y))) return true;
        return _attributes?.GetAttributesAt(coords).HasAnyFlags(flags) ?? false;
    }

    /// <summary>Side of a cell of the walls of buildings, in map units</summary>
    private const int WallCellSize = 50;

    private static (int, int) WallCell(int x, int y) => (x / WallCellSize, y / WallCellSize);

    private readonly Dictionary<uint, (uint Plot, Lands.Footprint[] Pieces, HashSet<(int, int)> Cells)> _walls = [];
    private readonly Dictionary<uint, HashSet<(int X, int Y)>> _plotWalls = []; // the walls of a plot's buildings and what they seal
    private HashSet<(int, int)>? _walled;

    /// <summary>The pieces of a building nobody walks through (docs/design/guilds/guild-land.md), on a plot <see cref="Cover"/> knows; tick only</summary>
    internal void Wall(uint building, Lands.Footprint[] pieces, uint plot = 0)
    {
        if (pieces.Length == 0) return;
        HashSet<(int, int)> cells = [];
        Fill(cells, pieces);
        _walls[building] = (plot, pieces, cells);
        Rework(plot);
    }

    /// <summary>The building is gone: the ground is again what the map file says</summary>
    internal void Unwall(uint building)
    {
        if (_walls.Remove(building, out var gone)) Rework(gone.Plot);
    }

    /// <summary>
    /// The squares of a plot, from the walls that stand on it now and nothing older: a server that saw them come and go and one that has just read
    /// them block the same ground. What is sealed stays on the plot
    /// </summary>
    private void Rework(uint plot)
    {
        HashSet<(int X, int Y)> now = [];
        foreach (var wall in _walls.Values)
        {
            if (wall.Plot == plot) now.UnionWith(wall.Cells);
        }

        SealCorners(now, _built.TryGetValue(plot, out var on) ? on.Area : (0, 0, int.MaxValue, int.MaxValue));
        if (now.Count == 0) _plotWalls.Remove(plot);
        else _plotWalls[plot] = now;

        if (_plotWalls.Count == 0)
        {
            _walled = null;
            return;
        }

        _walled = [];
        foreach (var cells in _plotWalls.Values) _walled.UnionWith(cells);
    }

    private static void Fill(HashSet<(int, int)> walled, Lands.Footprint[] pieces)
    {
        const int half = WallCellSize / 2;
        var cell = new Lands.Ground(half, half, half, half);
        foreach (var piece in pieces)
        {
            var corners = piece.Corners();
            var (left, right) = ((int)corners.Min(c => c.X) / WallCellSize, (int)corners.Max(c => c.X) / WallCellSize);
            var (top, bottom) = ((int)corners.Min(c => c.Y) / WallCellSize, (int)corners.Max(c => c.Y) / WallCellSize);
            for (var x = left; x <= right; x++)
            {
                for (var y = top; y <= bottom; y++)
                {
                    // every cell the piece touches: by their middles alone a turned wall is thinner than it is, and could be walked across
                    if (piece.Overlaps(new Lands.Footprint(x * WallCellSize + half, y * WallCellSize + half, cell, 0))) walled.Add((x, y));
                }
            }
        }
    }

    /// <summary>The ground of the map files alone, without the walls of buildings</summary>
    internal bool IsMapAttr(Coordinates coords, EMapAttributes flags) => _attributes?.GetAttributesAt(coords).HasAnyFlags(flags) ?? false;

    /// <summary>
    /// Where two walls touch at one corner of the squares only, a step too short to be looked at slips between them: the squares round that corner,
    /// two each way, are blocked too
    /// </summary>
    private static void SealCorners(HashSet<(int X, int Y)> walled, (int Left, int Top, int Right, int Bottom) area)
    {
        List<(int X, int Y)>? corners = null;
        foreach (var (x, y) in walled)
        {
            foreach (var side in (ReadOnlySpan<int>)[-1, 1])
            {
                if (walled.Contains((x + side, y + 1)) && !walled.Contains((x + side, y)) && !walled.Contains((x, y + 1)))
                    (corners ??= []).Add((side > 0 ? x + 1 : x, y + 1));
            }
        }

        foreach (var (x, y) in corners ?? [])
        {
            for (var dx = -2; dx < 2; dx++)
            {
                for (var dy = -2; dy < 2; dy++)
                {
                    var (left, top) = ((x + dx) * WallCellSize, (y + dy) * WallCellSize);
                    if (left >= area.Left && top >= area.Top && left + WallCellSize <= area.Right && top + WallCellSize <= area.Bottom) walled.Add((x + dx, y + dy));
                }
            }
        }
    }

    internal bool InWall(int x, int y) => _walled?.Contains(WallCell(x, y)) == true;

    /// <summary>
    /// Where to put who stands inside a building's wall: the nearest free ground with the same PvP rules that no closed ground parts from him, a
    /// place in a straight line that crosses nothing but walls first. No farther than a building and a little; null when there is none
    /// </summary>
    internal (int X, int Y)? OutOfWalls(int x, int y)
    {
        if (!InWall(x, y)) return null;
        var most = _walls.Values.SelectMany(w => w.Pieces).Max(p => Math.Sqrt(Math.Pow(p.Ground.Left + p.Ground.Right, 2) + Math.Pow(p.Ground.Back + p.Ground.Front, 2))) + 2 * WallCellSize;
        (int, int)? behind = null;
        for (var reach = WallCellSize; reach <= most; reach += WallCellSize)
        {
            for (var turn = 0; turn < 16; turn++)
            {
                var (sin, cos) = Math.SinCos(turn * Math.PI / 8);
                var (px, py) = (x + (int)Math.Round(sin * reach), y + (int)Math.Round(cos * reach));
                if (!CanBePut(x, y, px, py)) continue;
                if (OnlyWallsBetween(x, y, px, py)) return (px, py);
                behind ??= (px, py);
            }
        }

        return behind;
    }

    /// <summary>
    /// Whether who stands at (fromX, fromY) may be put at (x, y): free ground, no closed ground between, the same PvP rules
    /// </summary>
    internal bool CanBePut(int fromX, int fromY, int x, int y)
    {
        IMovementTerrain terrain = this;
        return terrain.IsWalkable(x, y) && !terrain.Closed(fromX, fromY, x, y) &&
               IsAttr(new Coordinates((uint)x, (uint)y), EMapAttributes.NON_PVP) == IsAttr(new Coordinates((uint)fromX, (uint)fromY), EMapAttributes.NON_PVP);
    }

    private bool OnlyWallsBetween(int fromX, int fromY, int toX, int toY)
    {
        var steps = (int)(Math.Sqrt(Math.Pow(toX - fromX, 2) + Math.Pow(toY - fromY, 2)) / 25) + 1;
        for (var i = 1; i <= steps; i++)
        {
            var at = new Coordinates((uint)(fromX + (toX - fromX) * i / steps), (uint)(fromY + (toY - fromY) * i / steps));
            if (_attributes?.GetAttributesAt(at).HasAnyFlags(EMapAttributes.BLOCK | EMapAttributes.OBJECT) == true) return false;
        }

        return true;
    }

    bool IMovementTerrain.Closed(int fromX, int fromY, int toX, int toY) => Rules?.Closed(fromX, fromY, toX, toY) ?? false;

    bool IMovementTerrain.IsWalkable(int x, int y) =>
        IsPositionInside(x, y) &&
        !IsAttr(new Coordinates((uint)x, (uint)y), EMapAttributes.BLOCK | EMapAttributes.OBJECT);

    public void SpawnEntity(IEntity entity)
    {
        if (Closing)
        {
            _logger.LogDebug("Copy {Number} of {Name} is closing: {Entity} not spawned", Number, Name, entity);
            return;
        }

        _pendingSpawns.Enqueue(entity);
    }

    /// <summary>
    /// Add a ground item which will automatically get destroyed after configured time
    /// </summary>
    /// <param name="item">Item to add on the ground, should not have any owner!</param>
    /// <param name="x">Position X</param>
    /// <param name="y">Position Y</param>
    /// <param name="amount">Only used for gold as we have a higher limit here</param>
    /// <param name="ownerName"></param>
    public void AddGroundItem(ItemInstance item, int x, int y, uint amount = 0, string? ownerName = null,
        TimeSpan? lifetime = null) => Lay(item, x, y, amount, ownerName, lifetime);

    /// <summary>As <see cref="AddGroundItem"/>, and gives what was laid down</summary>
    internal GroundItem Lay(ItemInstance item, int x, int y, uint amount = 0, string? ownerName = null, TimeSpan? lifetime = null)
    {
        if (_ownershipTime == TimeSpan.Zero) ownerName = null; // Game:Drops:OwnershipSeconds = 0: no ownership

        var groundItem = new GroundItem(_animationManager, _world.GenerateVid(), item, amount, ownerName)
        {
            PositionX = x, PositionY = y
        };

        // Claimed by a pickup in progress: wait for it (the item leaves the map and the timer is cancelled), or
        // for the claim to be released (no space) and destroy it then. A claim never released (the pickup threw)
        // must not keep the item forever.
        var tries = 0;
        groundItem.DestroyEventId = _events.EnqueueEvent(() =>
        {
            if (!groundItem.TryClaim())
            {
                if (++tries < DESTROY_TRIES) return TimeSpan.FromSeconds(1);
                _logger.LogWarning("Ground item {Vid} still claimed after {Tries} s, destroying it", groundItem.Vid,
                    DESTROY_TRIES);
            }

            // nobody picked it up: what was on the ground (made by a monster or dropped by a player) is gone from the supply
            if (groundItem.Item.ItemId == 1) EconomyMeter.Yang(MoveReason.GroundExpired, -(long)groundItem.Amount);
            else if (!groundItem.Item.IsKey) EconomyMeter.Items(MoveReason.GroundExpired, -(long)groundItem.Item.Count); // a key was never part of the supply
            DespawnEntity(groundItem);
            return TimeSpan.Zero;
        }, lifetime ?? GroundItem.Lifetime);

        if (!string.IsNullOrEmpty(ownerName))
        {
            groundItem.OwnershipEventId = _events.EnqueueEvent(() =>
            {
                groundItem.ClearOwnership();
                return TimeSpan.Zero;
            }, _ownershipTime);
        }

        SpawnEntity(groundItem);

        return groundItem;
    }

    /// <summary>
    /// Should only be called by World
    /// </summary>
    /// <param name="entity"></param>
    public void DespawnEntity(IEntity entity)
    {
        _logger.LogDebug("Despawn {Entity}", entity);

        // Remove entity from entities list in the next update
        _pendingRemovals.Enqueue(entity);
    }

    /// <summary>Tick thread only, as everything that reads the world (ADR-001)</summary>
    public IEntity? GetEntity(uint vid)
    {
        Simulation?.AssertTick(); // a dictionary read while the tick changes it can miss or throw
        return _entitiesByVid.GetValueOrDefault(vid);
    }
}
