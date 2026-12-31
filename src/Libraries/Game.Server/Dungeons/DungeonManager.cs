using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Core.Timekeeping;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Monsters;
using Pallasite.API.Game.World;
using Pallasite.Game.Content;
using Pallasite.Game.Extensions;
using Pallasite.Game.Persistence;
using Pallasite.Game.World;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.Dungeons;

/// <summary>
/// The dungeons of the data folder (<c>dungeons/*.json</c>) and the way into them: the leader talks to the guard, every member is checked in one
/// step of the tick, a copy is made, each one gets a place and a warp to the entry (docs/design/dungeons/instances.md). With no file nothing of this exists
/// for a player. Everything but the reading of the files runs on the tick.
/// </summary>
internal sealed partial class DungeonManager(ILogger<DungeonManager> logger, IFileProvider files, IWorld world, IOptions<GameOptions> options,
    ServerClock clock, SimulationThread? simulation = null, IMonsterManager? monsters = null, TimeProvider? time = null, IItemManager? items = null, GameEventManager? events = null,
    ICacheManager? cache = null, Channels.ChannelInfo? channel = null,
    Microsoft.Extensions.Configuration.IConfiguration? configuration = null) : ILoadable, IDungeonGuards, IOnlyCopied
{
    /// <summary>How far from the leader a member may be to go in with him, in game units</summary>
    internal const int MemberRange = 3000;

    /// <summary>How far from the guard the player may click, as a shop (the original's)</summary>
    internal const int GuardRange = 1000;

    private readonly Dictionary<string, DungeonFile> _byId = new();
    private Dictionary<uint, DungeonFile> _byNpc = new();

    /// <summary>The NPCs that are guards of a dungeon: no quest of a file uses them</summary>
    internal IEnumerable<uint> GuardNpcs => _byNpc.Keys;

    /// <summary>The items the prizes of the dungeons give, those of a dungeon that is off too: what waits is still paid</summary>
    internal IEnumerable<uint> PrizeItems => _all.Values.SelectMany(PrizeItemsOf);

    /// <summary>The items of one dungeon's prize, and what its entry and its phases take: the start and the check of quest files ask the same</summary>
    internal static IEnumerable<uint> PrizeItemsOf(DungeonFile d) => (d.Prize?.ItemList ?? []).Select(i => i.Item)
        .Concat(d.PhaseList.Select(p => p.GoOn?.Takes).Append(d.Entry.Takes).Select(t => t?.Item ?? 0).Where(i => i != 0));
    private readonly List<DungeonRun> _running = [];
    private readonly Dictionary<Guid, ServerTimestamp> _mayMakeFrom = new(); // by account
    private readonly List<Waiting> _waiting = [];
    private readonly Dictionary<uint, ServerTimestamp> _refusedUntil = new();
    private readonly List<Owed> _owed = [];
    private readonly TimeProvider _time = time ?? TimeProvider.System;

    /// <summary>A win whose prize is not counted yet: the character took part, and is not here or cannot receive now</summary>
    internal sealed class Owed(DungeonRun run, uint character, ServerTimestamp until)
    {
        public DungeonRun Run { get; } = run;
        public uint Character { get; } = character;
        public ServerTimestamp Until { get; } = until;
        public ServerTimestamp Next { get; set; }
        public bool Busy { get; set; }
        public bool Done { get; set; }
        public bool Told { get; set; }
        /// <summary>The tries of the claim of a waiting prize that failed (or threw)</summary>
        public int Failures { get; set; }

        /// <summary>When the tries are used the server stops asking every second: the guard still gives the prize, and the win is asked again now and then</summary>
        public TimeSpan Retry(int tries) => Failures >= tries ? TimeSpan.FromSeconds(60) : TimeSpan.FromSeconds(1);
    }

    private enum Answer { Pending, Yes, No }

    private sealed class Asked(PlayerEntity player, Answer answer)
    {
        public PlayerEntity Player { get; } = player;
        public Answer Answer { get; set; } = answer;
        public TimeSpan? FightAt { get; } = player.LastFightAt;
        public Quest.InternalQuest? Quest { get; set; }
    }

    /// <summary>An entry that waits for the answers of a party: no copy, no place and no cooldown until it goes in</summary>
    private sealed class Waiting(PlayerEntity leader, DungeonFile dungeon, long partyId, ServerTimestamp start, TimeSpan time)
    {
        public PlayerEntity Leader { get; } = leader;
        public DungeonFile Dungeon { get; } = dungeon;
        public long PartyId { get; } = partyId;
        public ServerTimestamp Start { get; } = start;
        public TimeSpan Time { get; } = time;
        public List<Asked> Members { get; } = [];
    }

    private int Left(Waiting waiting, ServerTimestamp now) =>
        (int)Math.Ceiling(Math.Max(0, (waiting.Time - clock.ElapsedBetween(waiting.Start, now)).TotalSeconds));

    /// <summary>For tests: the dice that draw the number of kills of a phase</summary>
    internal Random Dice { get; set; } = Random.Shared;

    internal DungeonRun? RunOf(Map copy) => _running.FirstOrDefault(r => r.Copy == copy);

    internal int Count => _byId.Count;

    /// <summary>The prize of a dungeon, also of one that is off (what waits is still given); null for an id that no file has</summary>
    internal DungeonPrize? PrizeOf(string id) => _all.GetValueOrDefault(id)?.Prize;

    internal DungeonFile? GetByNpc(uint npc) => _byNpc.GetValueOrDefault(npc);

    internal DungeonFile? Get(string id) => _byId.GetValueOrDefault(id);

    /// <summary>The dungeons that are on, ordered by id: the party finder's catalogue</summary>
    internal IReadOnlyList<DungeonFile> EnabledById() => [.. _byId.Values.OrderBy(d => d.Id, StringComparer.Ordinal)];

    internal int RunningCount => _running.Count;

    /// <summary>
    /// The base map of a dungeon only exists to be copied: no portal and no NPC takes anybody there, the guard does. A map that is also the
    /// guard's (the party gathers on it) stays open. Read after the files are, which is before the maps enter the world
    /// </summary>
    public bool IsOnlyCopied(string mapName) => _onlyCopied.Contains(mapName);

    public (string Map, int X, int Y)? ExitOf(string mapName) =>
        _all.Values.Where(d => string.Equals(d.Map, mapName, StringComparison.OrdinalIgnoreCase)).OrderBy(d => d.Id, StringComparer.Ordinal)
            .Select(d => ((string Map, int X, int Y)?)(d.Exit.Map, d.Exit.X, d.Exit.Y)).FirstOrDefault();

    /// <summary>
    /// Who steps into the old portal of the base map of a dungeon reads, once, how to come in: the name of the guard and the point where he
    /// stands (the cells of the world under the minimap, not the ones of the map). With several files for the map, the guard of the player's kingdom; none that is on: nothing
    /// </summary>
    public bool TellDoor(string mapName, PlayerEntity player)
    {
        ArgumentNullException.ThrowIfNull(player);
        var files = _byId.Values.Where(d => string.Equals(d.Map, mapName, StringComparison.OrdinalIgnoreCase)).OrderBy(d => d.Id, StringComparer.Ordinal).ToList();
        if (files.Count == 0) return false;
        var empire = player.Player.Empire;
        var file = files.FirstOrDefault(d => monsters?.GetMonster(d.Entry.Npc) is { } npc && npc.Empire == empire) ?? files[0];
        var language = player.Language;
        var guardName = monsters?.GetMonster(file.Entry.Npc)?.TranslatedName is { Length: > 0 } name ? name : file.Entry.Npc.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var guardMap = world.GetMapByName(file.GuardMap);
        if (guardMap is null || FindGuard(guardMap, file.Entry.Npc) is not { } guard) return false;
        player.SendText(Texts.Dungeons.Door, [file.NameIn(language), guardName, guard.PositionX / 100, guard.PositionY / 100]); // the cells of the world, the base of the map included: what the player reads under the minimap
        return true;
    }

    /// <summary>The guard of each (map, NPC), found once: the walk over the entities of the map is for a guard that is not known, or that is gone or put again</summary>
    private readonly Dictionary<(string Map, uint Npc), MonsterEntity> _guards = new();

    private MonsterEntity? FindGuard(IMap map, uint npc)
    {
        var key = (map.Name, npc);
        if (_guards.TryGetValue(key, out var known) && ReferenceEquals(map.GetEntity(known.Vid), known)) return known; // still the one that stands there
        _guards.Remove(key);
        var found = map.Entities.OfType<MonsterEntity>().FirstOrDefault(e => e.EntityClass == npc);
        if (found is not null) _guards[key] = found;
        return found;
    }

    private HashSet<string> _onlyCopied = new(StringComparer.OrdinalIgnoreCase); // built once, by Set
    /// <summary>The maps that are closed to walkers (only copied) and the dungeon each one belongs to: the start logs them</summary>
    internal List<(string Map, string Dungeon)> ClosedMaps { get; private set; } = [];

    private readonly Dictionary<string, DungeonFile> _all = new(); // every file that is right, off or on: the prize that waits and the way out of a player saved inside are read from here

    /// <summary>For tests: the dungeons that were read, instead of the folder. A file with <c>enabled: false</c> is kept but is not a way in</summary>
    internal void Set(IEnumerable<DungeonFile> dungeons)
    {
        _byId.Clear();
        _all.Clear();
        _guards.Clear(); // the files are read again: the places are looked for again
        var byNpc = new Dictionary<uint, DungeonFile>();
        var every = dungeons.ToList();
        foreach (var dungeon in every)
        {
            _all.Add(dungeon.Id, dungeon);
            if (!dungeon.Enabled) continue;
            _byId.Add(dungeon.Id, dungeon);
            byNpc.Add(dungeon.Entry.Npc, dungeon);
        }

        _byNpc = byNpc;
        _stones.Clear();
        _stones.AddRange(every.Where(d => d.Enabled && d.SharedFloor is not null).Select(d => new SharedStone(d)));
        // the base maps are closed to walkers; the map of any file that is also a guard's stays open, and so does one that is the exit of a file,
        // for the maps of a dungeon that is off (which may name a town)
        var guards = every.Select(d => d.GuardMap).ToHashSet(StringComparer.OrdinalIgnoreCase); // an open floor (M8) is not one: only its guard and a login put somebody there
        var exits = every.Select(d => d.Exit.Map).ToHashSet(StringComparer.OrdinalIgnoreCase);
        ClosedMaps = every.Where(d => !guards.Contains(d.Map) && (d.Enabled || !exits.Contains(d.Map))).Select(d => (d.Map, d.Id)).ToList();
        _onlyCopied = every.Where(d => !guards.Contains(d.Map) && (d.Enabled || !exits.Contains(d.Map))).Select(d => d.Map).ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>The bytes of every <c>dungeons/*.json</c>, read as the start reads them (also by the wiki export); every fault goes to <paramref name="report"/></summary>
    internal static async Task<List<(string, byte[])>> ReadFilesAsync(IFileProvider files, ContentReport report, CancellationToken token)
    {
        var raw = new List<(string, byte[])>();
        var folder = files.GetDirectoryContents("dungeons");
        if (folder.Exists)
        {
            var found = folder.Where(f => !f.IsDirectory && f.Name.EndsWith(".json", StringComparison.OrdinalIgnoreCase)).OrderBy(f => f.Name, StringComparer.Ordinal).ToList();
            if (found.Count > ContentFiles.MaxFiles)
            {
                report.Error("dungeons", "", ContentCodes.TooManyFiles, $"{found.Count} files: at most {ContentFiles.MaxFiles} are read");
                found.RemoveRange(ContentFiles.MaxFiles, found.Count - ContentFiles.MaxFiles);
            }

            foreach (var info in found)
            {
                // a file on disk is read the way --check-dungeons reads it (no link, the size before the bytes); another provider is read up to the limit
                if (!string.IsNullOrEmpty(info.PhysicalPath) && info.PhysicalPath is { } path)
                {
                    if (ContentFiles.Read(Path.GetDirectoryName(path)!, path, DungeonCheck.MaxBytes, report) is { } bytes) raw.Add((info.Name, bytes));
                    continue;
                }

                try
                {
                    await using var stream = info.CreateReadStream();
                    var buffer = new byte[DungeonCheck.MaxBytes + 1];
                    var length = 0;
                    int read;
                    while (length < buffer.Length && (read = await stream.ReadAsync(buffer.AsMemory(length), token)) > 0) length += read;
                    if (length > DungeonCheck.MaxBytes) report.Error(info.Name, "", ContentCodes.TooBig, $"the file has more than {DungeonCheck.MaxBytes} bytes");
                    else raw.Add((info.Name, buffer[..length]));
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    report.Error(info.Name, "", ContentCodes.FileUnreadable, "the file cannot be read");
                }
            }
        }

        return raw;
    }

    public async Task LoadAsync(CancellationToken token = default)
    {
        ListenToOthers();
        var report = new ContentReport();
        var raw = await ReadFilesAsync(files, report, token);

        options.Value.Dungeons.Limits.MaxMonsters = options.Value.Dungeons.MaxMonstersAtOnce;
        options.Value.Dungeons.Limits.MaxOfCopies = options.Value.Dungeons.MaxMonstersOfCopies;
        var good = DungeonCheck.Run(raw, options.Value.Dungeons.Limits, report);
        foreach (var warning in report.Faults.Where(f => f.Severity == ContentFault.Warning))
            logger.LogWarning("dungeons/{File} {Pointer}: {Message}", warning.File, warning.Pointer, warning.Message);
        // a file with a fault is no dungeon that is quietly missing: the start stops, with every fault at once (the owner's tool runs the same check before the file is put in place)
        if (report.ExitCode != 0) throw new FatalLoadException(DungeonCheck.Describe(report));
        Set(good.Select(g => g.File));
        if (ClosedMaps.Count > 0) logger.LogInformation("dungeons: maps closed to walkers (copied only): {Maps}", string.Join(", ", ClosedMaps.Select(c => $"{c.Map} ({c.Dungeon})")));
        if (good.Count > 0) logger.LogInformation("{Count} dungeons: {Ids}", good.Count, string.Join(", ", good.Select(d => d.File.Id + (d.File.Enabled ? "" : " (off)"))));
    }

    /// <summary>
    /// What only the world can say, checked once it is loaded, so the start stops and not the first party: the maps exist on this process, the
    /// entry and the exit are inside them, on ground that can be walked.
    /// </summary>
    internal void Validate(IWorld loaded)
    {
        // the quest of the prizes holds 2 flags for each dungeon that has one and the seed, of 64 for a quest
        var withPrize = _all.Values.Count(d => d.Prize is not null);
        var withWait = _all.Values.Count(d => d.Entry.Wait is not null); // one more flag each
        if (withPrize * 2 + withWait + 1 > QuestState.MaxFlagsPerQuest)
            throw new FatalLoadException($"dungeons: {withPrize} dungeons have a prize and {withWait} a wait between entries, and the state of a character holds {QuestState.MaxFlagsPerQuest - 1} values (two for a prize, one for a wait)");
        var faults = new List<string>();
        foreach (var dungeon in _all.Values.OrderBy(d => d.Id, StringComparer.Ordinal).ToList())
        {
            try
            {
                ValidateOne(loaded, dungeon);
            }
            catch (FatalLoadException e)
            {
                faults.Add(e.Message);
            }
        }

        // every fault at once, so the owner fixes them in one go
        if (faults.Count > 0) throw new FatalLoadException($"dungeons: {faults.Count} fault(s) in the world check:\n  " + string.Join("\n  ", faults));
    }

    // the prize and the exit of a dungeon are used while it is off too (what waits is paid, a player saved inside comes out)
    private void CheckPrizeItems(DungeonFile dungeon)
    {
        if (dungeon.Entry.Takes is { } takes && items is not null && items.GetItem(takes.Item) is null)
            throw new FatalLoadException($"dungeons/{dungeon.Id}: entry.takes has the item {takes.Item}, which is not in item_proto");

        if (items is not null && dungeon.PhaseList.Select(p => p.GoOn?.Takes?.Item ?? 0).FirstOrDefault(i => i != 0 && items.GetItem(i) is null) is var missing and not 0)
            throw new FatalLoadException($"dungeons/{dungeon.Id}: goOn.takes has the item {missing}, which is not in item_proto");

        foreach (var item in dungeon.Prize?.ItemList ?? [])
        {
            if (items is null) continue;
            var proto = items.GetItem(item.Item) ?? throw new FatalLoadException($"dungeons/{dungeon.Id}: the prize has the item {item.Item}, which is not in item_proto");
            var most = PlayerUtils.Inventory.MostInOnePlace(proto.Flags);
            if (item.Count > most)
                throw new FatalLoadException($"dungeons/{dungeon.Id}: the prize has {item.Count} of the item {item.Item}, more than one stack ({most})");
        }
    }

    private void CheckRises(DungeonFile dungeon)
    {
        if (monsters is null) return;
        foreach (var (from, into) in dungeon.RisesByVnum())
        {
            if (monsters.GetMonster(from) is null || monsters.GetMonster(into) is not { } risen)
                throw new FatalLoadException($"dungeons/{dungeon.Id}: rises {from} into {into}: both are monsters of mob_proto");
            if (risen.ResurrectionId != 0)
                throw new FatalLoadException($"dungeons/{dungeon.Id}: rises {from} into {into}, which has a resurrection number of its own: it would get up twice");
        }
    }

    /// <summary>A quest that nobody could have finished stops the start: called when the quests are loaded</summary>
    internal void CheckNeededQuests(Func<string, string?> why)
    {
        foreach (var dungeon in _byId.Values.Where(d => d.Enabled))
        {
            if (dungeon.Entry.NeedsQuest is { } quest && why(quest) is { } fault)
                throw new FatalLoadException($"dungeons/{dungeon.Id}: entry.needsQuest \"{quest}\": {fault}");
        }
    }

    /// <summary>A key number that the realm gives or asks for stops the start: called when everything that names items is loaded</summary>
    internal void CheckKeyItems(IReadOnlySet<uint> taken)
    {
        foreach (var dungeon in _byId.Values.Where(d => d.Enabled))
        {
            var clash = dungeon.PhaseList.SelectMany(KeyNumbers).FirstOrDefault(taken.Contains);
            if (clash != 0)
                throw new FatalLoadException($"dungeons/{dungeon.Id}: the key {clash} is an item that the realm gives or asks for (a drop, a shop, a chest, a recipe, a quest, a prize): a key needs a number of its own");
        }
    }

    /// <summary>The numbers that are keys in some dungeon, one that is off too</summary>
    internal IEnumerable<uint> AllKeys => _all.Values.SelectMany(d => d.PhaseList).SelectMany(KeyNumbers);

    /// <summary>Whether some dungeon, one that is off too, is played on this map</summary>
    internal bool Uses(string map) => _all.Values.Any(d => string.Equals(d.Map, map, StringComparison.OrdinalIgnoreCase));

    private static IEnumerable<uint> KeyNumbers(DungeonPhase phase) =>
        (phase.Keys ?? []).SelectMany(k => new[] { k.Item, k.OpensInto }).Where(x => x != 0);

    /// <summary>The keys and objects of a phase against the realm: items of one cell, NPCs, and monsters that the phase puts and puts again</summary>
    private void CheckKeys(World.World? real, Map map, DungeonFile dungeon, DungeonPhase phase, int i)
    {
        FatalLoadException Fault(string what) => new($"dungeons/{dungeon.Id}: phases[{i}] {what}");

        foreach (var number in KeyNumbers(phase))
        {
            if (items is null) break;
            var proto = items.GetItem(number) ?? throw Fault($"has the key {number}, which is not in item_proto");
            if (proto.Size != 1) throw Fault($"has the key {number}, which is larger than one cell");
        }

        foreach (var o in phase.Objects ?? [])
        {
            if (monsters is not null && monsters.GetMonster(o.Npc) is not { Type: EEntityType.NPC }) throw Fault($"has the object {o.Npc}, which is no NPC of mob_proto");
            if (!map.IsPositionInside(Corner(map, o.X, o.Y).X, Corner(map, o.X, o.Y).Y)) throw Fault($"has an object outside the map {map.Name}");
        }

        if (real is null || phase.Keys is not { Count: > 0 } keys) return;
        IEnumerable<uint> Vnums(PhaseSpawn s) => s.Group == 0 ? s.Kinds : Grouped(s.Group);
        IEnumerable<uint> Grouped(uint group) => real.GetGroup(group) is { } g ? g.Members.Select(m => m.Id).Append(g.Leader) : [];

        var put = (phase.Spawn ?? []).Concat(phase.Waves?.Spawn ?? []).SelectMany(Vnums)
            .Concat((phase.Thresholds ?? []).SelectMany(t => t.Group == 0 ? [t.Monster] : Grouped(t.Group))).ToHashSet();
        var again = (phase.Spawn ?? []).Where(s => s.BackAfterSeconds is not null).Concat(phase.Waves?.Spawn ?? []).SelectMany(Vnums).ToHashSet();
        foreach (var key in keys)
        {
            if (key.From!.FirstOrDefault(m => !put.Contains(m)) is var missing and not 0) throw Fault($"has a key from the monster {missing}, which the phase never puts");
            // one thing that falls at the first kill and ends the phase cannot run out: nothing uses it up before that, and it stays on the ground
            var once = key.EveryKills is [1, 1] && phase.EndsByTheOne(key.Item);
            // a line that draws its monster once may draw another one than the key's, and nothing comes after it
            if ((phase.Spawn ?? []).Any(s => s.OneOf is { } kinds && s.BackAfterSeconds is null && kinds.Any(key.From!.Contains) && !kinds.All(key.From!.Contains)))
                throw Fault($"has a key ({key.Item}) from only some of the monsters a line draws once (oneOf with no backAfterSeconds): it may never fall");
            if (!once && !key.From!.Any(again.Contains)) throw Fault($"has a key ({key.Item}) from monsters that never come back (backAfterSeconds or waves): its keys could run out");
        }
    }

    private void CheckExit(IWorld loaded, DungeonFile dungeon)
    {
        var exitMap = Local(loaded, dungeon.Exit.Map, dungeon, "exit.map");
        if (IsOnlyCopied(dungeon.Exit.Map))
            throw new FatalLoadException($"dungeons/{dungeon.Id}: the exit is on {dungeon.Exit.Map}, which is the base map of a dungeon: nobody can be sent there");
        CheckGround(exitMap, Corner(exitMap, dungeon.Exit.X, dungeon.Exit.Y), dungeon, "exit");
    }

    private void ValidateOne(IWorld loaded, DungeonFile dungeon)
    {
        if (!dungeon.Enabled)
        {
            CheckPrizeItems(dungeon);
            CheckExit(loaded, dungeon);
            return;
        }

        {
            var guardMap = Local(loaded, dungeon.GuardMap, dungeon, "entry.map");
            // a map with no spawn data at all (a test map) is not judged; one that has spawns and does not put the guard is refused
            if (loaded is Pallasite.Game.World.World world && guardMap.SpawnPoints.Count > 0 && !guardMap.SpawnPoints.Any(s => PartyFinding.FinderCatalogue.Spawned(s, world.GetGroup, world.GetGroupCollection).Contains(dungeon.Entry.Npc)))
                throw new FatalLoadException($"dungeons/{dungeon.Id}: the guard {dungeon.Entry.Npc} does not stand on {dungeon.GuardMap} (entry.map): no spawn point of that map puts it, so nobody can enter");
            var map = Local(loaded, dungeon.Map, dungeon, "map");
            foreach (var phase in dungeon.PhaseList)
            {
                if (phase.Until is { Vnum: > 0 } && BossLifeBackPerSecond(phase) is > MostLifeBackPerSecond and var rate)
                    logger.LogWarning("dungeons/{Dungeon}: the boss {Boss} can get back {Rate:0.#} % of its life a second: it may be beyond any group", dungeon.Id, phase.Until.Vnum, rate);
                if (phase.Boss is not { } boss || monsters?.GetMonster(phase.Until!.Vnum) is not { } row) continue;
                foreach (var warning in BossWarnings(boss, row)) logger.LogWarning("dungeons/{Dungeon}: {Warning}", dungeon.Id, warning);
            }

            if (dungeon.ExperiencePercent > 100) logger.LogWarning("dungeons/{Dungeon}: experiencePercent {Percent} is above 100: a dungeon that is faster than the open field is farmed", dungeon.Id, dungeon.ExperiencePercent);
            CheckPrizeItems(dungeon);
            CheckRises(dungeon);

            var entry = Corner(map, dungeon.Entry.X, dungeon.Entry.Y);
            CheckGround(map, entry, dungeon, "entry");
            if (dungeon.Entry.Guard is { } spot) CheckGround(guardMap, Corner(guardMap, spot.X, spot.Y), dungeon, "entry.guard");
            if (dungeon.SharedFloor is { At: { } floorAt } open)
            {
                CheckGround(map, Corner(map, floorAt.X, floorAt.Y), dungeon, "sharedFloor.at");
                CheckGround(map, Corner(map, open.X, open.Y), dungeon, "sharedFloor");
                if (monsters is not null && monsters.GetMonster(open.Npc) is not { Type: EEntityType.NPC })
                    throw new FatalLoadException($"dungeons/{dungeon.Id}: the npc {open.Npc} of sharedFloor is no NPC of mob_proto");
                if (items is not null && items.GetItem(open.Item) is null)
                    throw new FatalLoadException($"dungeons/{dungeon.Id}: the item {open.Item} of sharedFloor is not in item_proto");
            }
            else if (dungeon.SharedFloor is { } shared)
            {
                CheckGround(guardMap, Corner(guardMap, shared.X, shared.Y), dungeon, "sharedFloor");
                if (monsters is not null && monsters.GetMonster(shared.Stone) is null)
                    throw new FatalLoadException($"dungeons/{dungeon.Id}: the stone {shared.Stone} of sharedFloor is not in mob_proto");
            }

            CheckExit(loaded, dungeon);
            for (var i = 0; i < dungeon.PhaseList.Count; i++)
            {
                var phase = dungeon.PhaseList[i];
                CheckGround(map, Corner(map, phase.At.X, phase.At.Y), dungeon, $"phases[{i}].at");
                if (phase.GoOn is { } goOn)
                {
                    foreach (var npc in phase.Smiths?.DrawnFrom?.Select(s => s.Npc) ?? [goOn.Npc])
                    {
                        if (monsters is not null && monsters.GetMonster(npc) is not { Type: EEntityType.NPC })
                            throw new FatalLoadException($"dungeons/{dungeon.Id}: phases[{i}] has the npc {npc} on its rest, which is no NPC of mob_proto");
                    }

                    CheckGround(map, Corner(map, goOn.X, goOn.Y), dungeon, $"phases[{i}].goOn");
                    if (phase.Spawn is null) continue;
                }

                CheckKeys(loaded as World.World, map, dungeon, phase, i);
                if (loaded is World.World real)
                {
                    foreach (var (what, list) in new[] { ("spawn", phase.AtStart()), ("waves.spawn", phase.Waves?.Spawn) })
                    {
                        var size = (list ?? []).Sum(s => DungeonRun.SizeOf(real, s));
                        if (size > MostAtOnce(dungeon))
                            throw new FatalLoadException($"dungeons/{dungeon.Id}: phases[{i}].{what} puts {size} monsters (the groups counted): at most {MostAtOnce(dungeon)}");
                    }

                    // each phase can end: a wave waits for room for the whole of it, and kills are only counted from what is put
                    var wave = (phase.Waves?.Spawn ?? []).Sum(s => DungeonRun.SizeOf(real, s));
                    if (phase.Waves is { } w && wave > w.MaxAlive)
                        throw new FatalLoadException($"dungeons/{dungeon.Id}: phases[{i}].waves puts {wave} monsters at once and allows {w.MaxAlive} alive: no wave would ever come");
                    if (phase.Waves is null && phase.GoOn is null && phase.Until.Kind == PhaseEnd.EndKind.Kills && !(phase.Spawn ?? []).Any(s => s.BackAfterSeconds is not null))
                    {
                        var put = (phase.Spawn ?? []).Sum(s => DungeonRun.SizeOf(real, s)) +
                                  (phase.Thresholds ?? []).Sum(t => t.Group != 0 ? t.Count * (1 + (real.GetGroup(t.Group)?.Members.Length ?? 0)) : t.Count);
                        if (phase.Until.Kills![1] > put)
                            throw new FatalLoadException($"dungeons/{dungeon.Id}: phases[{i}] ends after up to {phase.Until.Kills[1]} kills and puts only {put} monsters (no waves): it could never end");
                    }
                }

                if (loaded is World.World calls && phase.Thresholds is { Count: > 0 } called)
                {
                    // what the boss calls comes on top of what the phase put: together they stay inside the limit
                    var together = (phase.Spawn ?? []).Sum(s => DungeonRun.SizeOf(calls, s)) +
                                   called.Sum(t => t.Group != 0 ? t.Count * (1 + (calls.GetGroup(t.Group)?.Members.Length ?? 0)) : t.Count);
                    if (together > MostAtOnce(dungeon))
                        throw new FatalLoadException($"dungeons/{dungeon.Id}: phases[{i}] and what its boss calls are {together} monsters (the groups counted): at most {MostAtOnce(dungeon)}");
                    foreach (var t in called.Where(t => t.Group != 0 && calls.GetGroup(t.Group) is { } g && (g.Leader == phase.Until.Vnum || g.Members.Any(m => m.Id == phase.Until.Vnum))))
                        throw new FatalLoadException($"dungeons/{dungeon.Id}: phases[{i}] has a threshold with the group {t.Group}, which has the boss's own kind");
                }

                if (phase.Waves is { ExperiencePercent: > 100 }) logger.LogWarning("dungeons/{Dungeon}: phases[{Phase}] waves give {Percent} % of the experience: more than the monsters themselves", dungeon.Id, i, phase.Waves.ExperiencePercent);
                if (phase.Waves is { Around: not 0, ExperienceFor: null }) logger.LogWarning("dungeons/{Dungeon}: phases[{Phase}] has waves.around without experienceFor: every helper gives experience", dungeon.Id, i);
                if (phase.Waves is { Drops: true }) logger.LogWarning("dungeons/{Dungeon}: phases[{Phase}] has waves that drop: farming them is possible, the time of the copy is the limit", dungeon.Id, i);
                foreach (var t in phase.Thresholds ?? [])
                {
                    if (t.Group != 0 && (loaded as World.World)?.GetGroup(t.Group) is null)
                        throw new FatalLoadException($"dungeons/{dungeon.Id}: phases[{i}] has a threshold with the group {t.Group}, which is not in group.txt");
                    if (t.Group == 0 && monsters is not null && monsters.GetMonster(t.Monster) is null)
                        throw new FatalLoadException($"dungeons/{dungeon.Id}: phases[{i}] has a threshold with the monster {t.Monster}, which is not in mob_proto");
                }

                foreach (var end in (phase.Doors ?? []).SelectMany(o => o.To.Append(new DungeonPoint(o.X, o.Y))))
                {
                    CheckGround(map, Corner(map, end.X, end.Y), dungeon, $"door or its end at ({end.X}, {end.Y}) of phases[{i}]");
                }

                // a line that draws its place is looked at in each of them
                foreach (var s in phase.AtStart().Concat(phase.Waves?.Spawn ?? []).SelectMany(l => l.Places is { } spots ? spots.Select(p => l with { X = p.X, Y = p.Y }) : [l]))
                {
                    if (s.Group != 0 && (loaded as World.World)?.GetGroup(s.Group) is null)
                        throw new FatalLoadException($"dungeons/{dungeon.Id}: phases[{i}] puts the group {s.Group}, which is not in group.txt");
                    if (s.Group != 0 && phase.TrueOne is { } stone && (loaded as World.World)!.GetGroup(s.Group) is { } beside &&
                        (beside.Leader == stone.Monster || beside.Members.Any(m => m.Id == stone.Monster)))
                        throw new FatalLoadException($"dungeons/{dungeon.Id}: phases[{i}] puts beside trueOne the group {s.Group}, which holds the monster of the true one");
                    if (s.BackAfterSeconds is not null && s.Group != 0 && (loaded as World.World)!.GetGroup(s.Group) is { } back &&
                        back.Members.Select(m => m.Id).Append(back.Leader).FirstOrDefault(phase.Until.Names) is var ends and not 0)
                        throw new FatalLoadException($"dungeons/{dungeon.Id}: phases[{i}] ends by the monster {ends}, which the group {s.Group} brings back");
                    if (s.Closes is not null && monsters?.GetMonster(s.Monster) is { } gate &&
                        ((gate.AiFlag & EAiFlags.NO_MOVE) == 0 || gate.ResurrectionId != 0 || dungeon.RisesByVnum().ContainsKey(s.Monster)))
                        throw new FatalLoadException($"dungeons/{dungeon.Id}: phases[{i}] closes a way with the monster {s.Monster}: a gate does not move and does not get up again");
                    if (s.Group == 0 && monsters is not null && s.Kinds.FirstOrDefault(k => monsters.GetMonster(k) is null) is var unknown and not 0)
                        throw new FatalLoadException($"dungeons/{dungeon.Id}: phases[{i}] puts the monster {unknown}, which is not in mob_proto");
                    if (phase.Waves is { Around: not 0, Spawn: { } near } && near.Any(n => ReferenceEquals(n, s))) continue; // it comes next to the boss, wherever he is
                    if (!map.IsPositionInside(Corner(map, s.X, s.Y).X, Corner(map, s.X, s.Y).Y))
                        throw new FatalLoadException($"dungeons/{dungeon.Id}: phases[{i}] puts a monster outside the map {map.Name}");
                    // a point with no free ground would close the copy in the middle of a run: it stops the start instead (an NPC ignores the ground)
                    var ignoresGround = s.Group == 0 && s.Kinds.All(k => monsters?.GetMonster(k) is { Type: EEntityType.NPC or EEntityType.WARP or EEntityType.GOTO });
                    // a monster that does not move is put on the point itself: a true one among false ones needs that very point free, or one place takes nothing
                    var stands = phase.TrueOne is not null && ((monsters?.GetMonster(s.Monster)?.AiFlag ?? default) & EAiFlags.NO_MOVE) != 0;
                    if (!ignoresGround && (!map.HasFreeGroundNear(s.X, s.Y) || (stands && map.IsAttr(new Coordinates((uint)Corner(map, s.X, s.Y).X, (uint)Corner(map, s.X, s.Y).Y), Walls | EMapAttributes.NON_PVP))))
                        throw new FatalLoadException($"dungeons/{dungeon.Id}: phases[{i}] puts a monster at ({s.X}, {s.Y}), where there is no ground that can be walked");
                }
            }
        }
    }

    /// <summary>What a boss with moves may be and is likely a mistake</summary>
    internal static IEnumerable<string> BossWarnings(PhaseBoss boss, MonsterData row)
    {
        if (!boss.PlainBlows && (row.ImmuneFlag & Entity.ImmuneStun) == 0)
            yield return $"the boss {row.Id} hits only by moves and is not immune to stun: stunned again and again it never acts";
        foreach (var move in boss.Moves ?? [])
        {
            if (move.Reach * 100 < PlayerEntity.MELEE_REACH)
                yield return $"the move {move.Id} reaches less than the melee reach of the boss {row.Id}: who hits it from the edge of his own reach is not touched";
        }
    }

    private const double MostLifeBackPerSecond = 5;

    /// <summary>The most of its life, in percent a second, that the boss of a phase can get back with everything that stands still standing</summary>
    internal static double BossLifeBackPerSecond(DungeonPhase phase)
    {
        long sooner = 0, plus = 0, each = 0;
        foreach (var line in phase.Spawn ?? [])
        {
            var aids = (phase.BossAids ?? []).Where(a => line.Group == 0 && line.Kinds.Contains(a.Monster)).ToList();
            if (aids.Count == 0) continue;
            // a drawn line is one of its kinds: the worst one counts
            sooner += (long)line.Count * aids.Max(a => a.LifeBackSooner);
            plus += (long)line.Count * aids.Max(a => a.LifeBackPlus);
            each += (long)line.Count * aids.Max(a => a.LifeBackPercent);
        }

        var rate = each / DungeonRun.LifeBackEvery.TotalSeconds;
        if ((phase.LifeBack ?? []).FirstOrDefault(l => l.Monster == phase.Until?.Vnum) is { } own)
        {
            var band = (phase.Boss?.Bands ?? []).Select(b => b.LifeBackPlus).DefaultIfEmpty(0).Max();
            rate += Math.Min(100, own.Percent + plus + band) / (double)Math.Max(1, own.Every - sooner);
        }

        return rate;
    }

    private static Map Local(IWorld loaded, string name, DungeonFile dungeon, string what) =>
        loaded.GetMapByName(name) as Map ??
        throw new FatalLoadException($"dungeons/{dungeon.Id}: {what} {name} is not a map of this process (the places live in its memory)");

    /// <summary>Where, around a point, the member of this slot stands: one to three paces from the others (a pace is 100 units), a place each for 33, on ground that can be walked. Slot 0 stands on the point</summary>
    private static readonly (int X, int Y)[] Around =
    [
        (0, 0), (100, 0), (-100, 0), (0, 100), (0, -100), (100, 100), (-100, 100), (100, -100), (-100, -100),
        (200, 0), (-200, 0), (0, 200), (0, -200), (200, 200), (-200, 200), (200, -200), (-200, -200),
        (300, 0), (-300, 0), (0, 300), (0, -300), (300, 100), (-300, 100), (300, -100), (-300, -100),
        (100, 300), (-100, 300), (100, -300), (-100, -300), (300, 300), (-300, 300), (300, -300), (-300, -300),
    ];

    private const EMapAttributes Walls = EMapAttributes.BLOCK | EMapAttributes.OBJECT;

    private static bool Free(Map map, int x, int y) => map.IsPositionInside(x, y) && !map.IsAttr(new Coordinates((uint)x, (uint)y), Walls);

    /// <summary>The straight line from the point to the place is free too (a thin wall between them is not walked through): looked at every 50 units</summary>
    private static bool LineFree(Map map, (int X, int Y) from, (int X, int Y) to)
    {
        var steps = Math.Max(Math.Abs(to.X - from.X), Math.Abs(to.Y - from.Y)) / 50;
        for (var s = 1; s < steps; s++)
        {
            if (!Free(map, from.X + (to.X - from.X) * s / steps, from.Y + (to.Y - from.Y) * s / steps)) return false;
        }

        return true;
    }

    internal static (int X, int Y) Spread(IMap? map, (int X, int Y) point, int slot)
    {
        if (map is not Map m) return point; // a map that is not in this process (an exit on another core): no ground to look at, the point itself
        for (var i = 0; i < Around.Length; i++)
        {
            var (x, y) = (point.X + Around[(slot + i) % Around.Length].X, point.Y + Around[(slot + i) % Around.Length].Y);
            if (Free(m, x, y) && LineFree(m, point, (x, y))) return (x, y);
        }

        return point;
    }

    /// <summary>Where a character looks on a floor: toward the first thing the phase puts (null: it puts nothing, or it is on the floor's own point)</summary>
    internal static (int X, int Y)? LookOf(Map copy, DungeonPhase? phase, (int X, int Y) floor)
    {
        // never toward a drawn place: the look is taken before the draw
        var first = phase?.AtStart().FirstOrDefault(l => l.Places is null) is { } own ? own : phase?.Waves?.Spawn is { Count: > 0 } wave ? wave[0] : null;
        if (first is null) return null;
        var at = Corner(copy, first.X, first.Y);
        return at == floor ? null : at;
    }

    internal static (int X, int Y) Corner(Map map, int x, int y) => ((int)map.Position.X + x * 100, (int)map.Position.Y + y * 100);

    private static void CheckGround(Map map, (int X, int Y) at, DungeonFile dungeon, string what)
    {
        if (!map.IsPositionInside(at.X, at.Y))
            throw new FatalLoadException($"dungeons/{dungeon.Id}: the {what} is outside the map {map.Name}");
        if (map.IsAttr(new Coordinates((uint)at.X, (uint)at.Y), EMapAttributes.BLOCK | EMapAttributes.OBJECT))
            throw new FatalLoadException($"dungeons/{dungeon.Id}: the {what} is on ground that cannot be walked");
    }

    /// <summary>A click on an NPC: true when it is the guard of a dungeon (the caller does not look for a quest then: this does, for a step under way). It runs on the tick</summary>
    public bool Talks(IEntity npc, IPlayerEntity player)
    {
        if (player is not PlayerEntity entity) return false;
        if (npc is not MonsterEntity { Proto.Type: EEntityType.NPC }) return false; // a monster of the same vnum is no guard
        // the NPC of a rest phase inside the copy, else the guard of a dungeon
        var resting = entity.Map is Map { Rules: DungeonRun run } && ReferenceEquals(run.GoOnNpc, npc) ? run : null;
        DungeonFile? dungeon = null;
        if (resting is null && (!_byNpc.TryGetValue(npc.EntityClass, out dungeon) || !StandsAsGuard(dungeon, npc))) return false;
        if (npc.Map != entity.Map || entity.DistanceTo(npc) > GuardRange)
        {
            entity.SendText(Texts.Dungeons.GuardFar);
            return true; // the guard's, and too far to talk: no quest of it either
        }

        // A quest step under way that asks for him has the click of who is at the door. Never of who is inside a copy or has a place in one:
        // for him the guard is the way out or back
        bool Outside() => entity.CopyPlace is null && ((World.World)world).PlaceOf(entity.Player.Id) is null;
        if (resting is null && events is not null && Outside() &&
            GameEventManager.AStepAsks(npc.EntityClass, entity))
        {
            GameEventManager.RunWithoutWaiting(events.OnNpcClickAsync(npc.EntityClass, entity, npc.Vid, (Texts.Dungeons.EnterChoice, () => RunOnTheTickAsync(() =>
            {
                // he read the choice for a while: with a place by now, "enter" would be the way out
                if (!Outside()) return Task.CompletedTask;
                if (npc.Map != entity.Map || entity.DistanceTo(npc) > GuardRange) entity.SendText(Texts.Dungeons.GuardFar);
                else Talk(entity, dungeon!);
                return Task.CompletedTask;
            }))), logger);
            return true;
        }

        _ = RunOnTheTickAsync(() =>
        {
            if (resting is not null) resting.TalkGoOn(entity);
            else Talk(entity, dungeon!);
            return Task.CompletedTask;
        });
        return true;
    }

    /// <summary>
    /// Whether this NPC is the guard of the dungeon and not only one of the same vnum: on the guard's map (near <c>entry.guard</c>, when the file
    /// says where), or inside a copy of this dungeon, where it is the way out. Elsewhere the click belongs to whoever else talks with that NPC
    /// </summary>
    private static bool StandsAsGuard(DungeonFile dungeon, IEntity npc)
    {
        if (npc.Map is not Map map) return false;
        if (map.IsCopy) return map.Rules is DungeonRun run && run.File == dungeon;
        if (!string.Equals(map.Name, dungeon.GuardMap, StringComparison.OrdinalIgnoreCase)) return false;
        if (dungeon.Entry.Guard is not { } at) return true;
        var (x, y) = Corner(map, at.X, at.Y);
        return Math.Abs(npc.PositionX - x) <= GuardRange && Math.Abs(npc.PositionY - y) <= GuardRange;
    }

    private Task RunOnTheTickAsync(Func<Task> work) => simulation is null ? work() : simulation.RunAsync(work);

    private void Talk(PlayerEntity player, DungeonFile dungeon)
    {
        if (player.LeftTheGame) return;
        if (player.CopyPlace is not null)
        {
            player.LeaveByWill(options.Value.Dungeons.FightSeconds); // the guard of the way out
            return;
        }

        TryEnter(player, dungeon);
        if (player.GetQuestInstance<Quest.DungeonQuest>() is { } own && PrizeBook.Due(own.State) is not null) _ = RunOnTheTickAsync(() => ClaimAsync(player));
    }

    /// <summary>The whole entry, in one step of the tick with no await: check everybody, make the copy, give the places, warp. Nothing is half done</summary>
    internal bool TryEnter(PlayerEntity leader, DungeonFile dungeon)
    {
        var now = clock.Now;
        if (dungeon.SharedFloor?.At is { } floorAt) return TakeToFloor(leader, dungeon, floorAt);
        if (dungeon.SharedFloor is not null)
        {
            TellStone(leader, dungeon, now);
            return false;
        }

        if (_waiting.Find(w => w.Leader == leader) is { } open)
        {
            leader.SendText(Texts.Dungeons.StillAsking, Left(open, now));
            return false;
        }

        if (_refusedUntil.TryGetValue(leader.Player.Id, out var until) && clock.ElapsedBetween(now, until) > TimeSpan.Zero)
        {
            leader.SendText(Texts.Dungeons.AskAgainWait, (int)Math.Ceiling(clock.ElapsedBetween(now, until).TotalSeconds));
            return false;
        }

        if (!Check(leader, dungeon, now, out var members)) return false;
        // a party is asked: the leader's click is his yes and the others say theirs. Alone, or with the question off, it goes in at once
        return options.Value.Dungeons.ConsentSeconds > 0 && members.Count > 1 ? Begin(leader, dungeon, members, now) : Go(leader, dungeon, members, now);
    }

    /// <summary>Everything that can refuse the entry, with nothing changed: the leader reads the first reason</summary>
    private bool Check(PlayerEntity leader, DungeonFile dungeon, ServerTimestamp now, out List<PlayerEntity> members, bool saidYes = false)
    {
        if (leader.RefuseWatching()) // a copy of his own would count against the server's
        {
            members = [];
            return false;
        }

        members = [];
        var real = (World.World)world;
        if (leader.WhyNotEnter(dungeon.Map) is { } closed)
        {
            leader.SendText(closed.Text, closed.Argument); // the same words as a portal
            return false;
        }

        var map = real.GetMapByName(dungeon.GuardMap) as Map; // where the guard stands and the party gathers
        if (map is null || leader.SpawnedOn != map || map.IsCopy)
        {
            leader.SendText(Texts.Dungeons.WrongPlace);
            return false;
        }

        if (LacksOnHisOwn(leader, leader, dungeon)) return false; // before the number of players: a group does not mend it

        // the shut place too: nobody is to gather a party for a door that does not open
        if (dungeon.Entry.ShutSeconds is not null && ShutMinutes(dungeon, now) is > 0 and var minutes)
        {
            leader.SendText(Texts.Dungeons.Shut, minutes);
            return false;
        }

        var found = Members(real, leader, dungeon);
        if (found is null) return false;
        members = found;
        if (members.Any(m => !m.MayEnter(dungeon.Map)))
        {
            leader.SendText(Texts.Travel.MapClosed);
            return false;
        }

        foreach (var member in members)
        {
            if (!Ready(real, member, leader, map, dungeon)) return false;
        }

        var account = leader.Connection.AccountId ?? Guid.Empty;
        if (TooManyRuns(leader)) return false;

        if (EntryWaitSeconds(account, now) is > 0 and var seconds)
        {
            leader.SendText(Texts.Dungeons.TooSoon, seconds);
            return false;
        }

        return !ServerFull(leader, dungeon, saidYes ? members : null); // last: who has a reason of his own reads that one
    }

    /// <summary>
    /// What the copies count against the server's limit: none that is closing or won, which put nothing more; whole, one whose first floor has not
    /// begun; else what lives in it, never under half its number at once, so that waves and calls have room to come back into
    /// </summary>
    internal int HeldMonsters()
    {
        var held = 0;
        foreach (var run in _running)
        {
            if (run.Copy.Closing || run.Now == DungeonRun.Stage.Won) continue;
            held += run.Phase < 0 ? run.MostAtOnce : Math.Max(run.Alive, (run.MostAtOnce + 1) / 2);
        }

        return held;
    }

    /// <summary>
    /// True, and the leader and those who said yes are told, when one more copy of this file, counted whole, would pass the server's limit. Asked
    /// only to make a copy, never of who goes back to one
    /// </summary>
    private bool ServerFull(PlayerEntity leader, DungeonFile dungeon, List<PlayerEntity>? saidYes = null)
    {
        var would = HeldMonsters() + MostAtOnce(dungeon);
        if (would <= options.Value.Dungeons.MaxMonstersOfCopies) return false;
        WarnFilling(would);
        leader.SendText(Texts.Dungeons.ServerBusy);
        foreach (var member in saidYes ?? [])
        {
            if (member != leader) member.SendText(Texts.Dungeons.ServerBusy);
        }

        return true;
    }

    private static readonly TimeSpan FillingWarnEvery = TimeSpan.FromMinutes(10);
    private ServerTimestamp? _warnedFilling;

    /// <summary>Past four fifths of the limit: a line for the operator and a notice to the staff online, not more often than every ten minutes</summary>
    private void WarnFilling(int reached)
    {
        var limit = options.Value.Dungeons.MaxMonstersOfCopies;
        var now = clock.Now;
        if (reached * 5L <= limit * 4L || (_warnedFilling is { } last && clock.ElapsedBetween(last, now) < FillingWarnEvery)) return;
        _warnedFilling = now;
        var held = HeldMonsters();
        logger.LogWarning("Dungeons: {Held} monsters counted in the copies, of {Limit} (Game:Dungeons:MaxMonstersOfCopies): past four fifths, or a copy was refused", held, limit);
        foreach (var player in world.GetPlayers())
        {
            if (player is PlayerEntity { IsStaff: true } staff) staff.SendText(Texts.Dungeons.ServerFilling, held, limit);
        }
    }

    private int MostAtOnce(DungeonFile dungeon) => dungeon.MonstersAtOnce ?? options.Value.Dungeons.MaxMonstersAtOnce;

    /// <summary><c>shutSeconds</c>: until when nobody goes in, by the place (in memory: a restart opens it)</summary>
    private readonly Dictionary<string, ServerTimestamp> _shut = new(StringComparer.Ordinal);

    /// <summary>The minutes until a shut place opens, at least 1; 0 when it is open. It stays shut while a copy of it runs</summary>
    internal int ShutMinutes(DungeonFile dungeon, ServerTimestamp now)
    {
        var key = WaitKey(dungeon);
        if (!_shut.TryGetValue(key, out var until)) return 0;
        var left = clock.ElapsedBetween(now, until);
        if (left <= TimeSpan.Zero && !_running.Exists(r => WaitKey(r.File) == key))
        {
            _shut.Remove(key);
            return 0;
        }

        return Math.Max(1, (int)Math.Ceiling(left.TotalMinutes));
    }

    /// <summary>The longest wait after an entry that made a copy and did not happen: short, so it can be tried again, but not free</summary>
    private const int FailedEntryWaitSeconds = 10;

    /// <summary>On any channel of the realm</summary>
    internal int EntryWaitSeconds(Guid account, ServerTimestamp now) => Math.Max(OwnWaitSeconds(account, now), WaitElsewhere(account, now));

    private int OwnWaitSeconds(Guid account, ServerTimestamp now) =>
        _mayMakeFrom.TryGetValue(account, out var from) ? Math.Max(0, (int)Math.Ceiling(clock.ElapsedBetween(now, from).TotalSeconds)) : 0;

    /// <summary>The wait until this account makes its next copy: all of <c>EntryEverySeconds</c> after an entry that went</summary>
    private void WaitAfterEntry(Guid account, ServerTimestamp now, bool went)
    {
        var every = options.Value.Dungeons.EntryEverySeconds;
        _mayMakeFrom[account] = clock.Advance(now, TimeSpan.FromSeconds(went ? every : Math.Min(FailedEntryWaitSeconds, every)));
        _tellNow = true;
    }

    /// <summary>The live copies of an account and of an address, at the guard and at a stone: true, and the leader is told, when he has as many as he may</summary>
    private bool TooManyRuns(PlayerEntity leader)
    {
        var account = leader.Connection.AccountId ?? Guid.Empty;
        if (_running.Count(r => r.Account == account && !r.Copy.Closing) + LiveElsewhere(account) >= options.Value.Dungeons.MaxLivePerAccount)
        {
            leader.SendText(Texts.Dungeons.TooManyOpen);
            return true;
        }

        var address = AddressKeyOf(leader.Connection.RemoteIpAddress);
        var perAddress = options.Value.Dungeons.MaxLivePerAddress;
        if (perAddress > 0 && address is not null && leader.Groups.Count == 0 && _running.Count(r => r.Address == address && !r.Copy.Closing) + LiveElsewhere(address) >= perAddress)
        {
            leader.SendText(Texts.Dungeons.TooManyOpen);
            return true;
        }

        return false;
    }

    /// <summary>The copy, the places and the warps, in one step with no await (everything was checked just before)</summary>
    internal bool Go(PlayerEntity leader, DungeonFile dungeon, List<PlayerEntity> members, ServerTimestamp now, ItemInstance? toll = null)
    {
        var real = (World.World)world;
        var account = leader.Connection.AccountId ?? Guid.Empty;
        // never 0: a party id, or the character when it goes alone (below zero, so it is never a party's)
        var owner = leader.Party?.Id ?? -(long)leader.Player.Id;
        if (ServerFull(leader, dungeon)) return false; // the stone and the object of an open floor come here with no Check: nothing is taken yet
        var copy = real.MakeCopy(dungeon.Map, owner);
        if (copy is null)
        {
            leader.SendText(Texts.Dungeons.NoFreeCopy);
            return false;
        }

        WaitAfterEntry(account, now, went: false); // until it has gone
        copy.IdleLimit = TimeSpan.FromSeconds(options.Value.Dungeons.EmptySeconds);
        copy.Horses = !dungeon.NoHorses; // before the places: a rider who takes one stays in the saddle
        var entry = Corner(copy, dungeon.Entry.X, dungeon.Entry.Y);
        var exitMap = (Map)real.GetMapByName(dungeon.Exit.Map)!;
        var exit = Corner(exitMap, dungeon.Exit.X, dungeon.Exit.Y);
        var made = new List<PlayerEntity>(members.Count);
        foreach (var member in members)
        {
            if (real.Enter(member.Player.Id, copy, entry, exit) is { } given) (given.Slot, given.Look) = (made.Count, LookOf(copy, dungeon.PhaseList is { Count: > 0 } list ? list[0] : null, entry));
            else
            {
                // nobody goes: what was given is taken back and the copy ends with the places it had
                foreach (var done in made) real.RemovePlace(done.Player.Id);
                copy.Closing = true;
                leader.SendText(Texts.Dungeons.NoFreeCopy);
                return false;
            }

            made.Add(member);
        }

        var run = new DungeonRun(copy, dungeon, now, account, real, Dice, TimeSpan.FromSeconds(dungeon.WonSeconds ?? options.Value.Dungeons.WonSeconds),
            options.Value.Dungeons.NoActCloseSeconds > 0 ? TimeSpan.FromSeconds(options.Value.Dungeons.NoActCloseSeconds) : null, classes: options.Value.Lycan.Enabled ? 5 : 4)
        {
            OnWon = Won,
            OnLeft = Left,
            Log = logger,
            MostAtOnce = MostAtOnce(dungeon),
            WorkPercent = options.Value.Dungeons.PhaseWorkPercent,
            PhaseActs = options.Value.Dungeons.PhaseActs,
            Address = leader.Groups.Count > 0 ? null : AddressKeyOf(leader.Connection.RemoteIpAddress), // never written down: only in memory and told to the other channels, for this count
        };
        copy.Rules = run;
        _running.Add(run);
        WarnFilling(HeldMonsters());
        var leaderPays = toll is not null || dungeon.Entry.Takes is { LeaderOnly: true };
        if (leaderPays) (made[0], made[made.IndexOf(leader)]) = (leader, made[0]); // his travel begins first: nobody goes when he cannot
        foreach (var member in made)
        {
            var slot = member.CopyPlace?.Slot ?? 0;
            var at = Spread(copy, entry, slot);
            // one who goes up dead stands up there with the life of a restart (death does not travel), so this death is paid here, once
            member.SettleDeathLoss();
            member.EnterCopy(at.X, at.Y);
            if (member.WarpTo is null)
            {
                if (leaderPays && member == leader)
                {
                    // nobody goes when the leader who pays cannot go: nothing is taken and the copy ends
                    foreach (var other in made)
                    {
                        real.RemovePlace(other.Player.Id);
                        if (other != leader) other.SendText(Texts.Dungeons.Left, leader.Name);
                    }

                    logger.LogWarning("Dungeon {Id}: the warp of the leader {Name} to the entry was refused: nobody goes", dungeon.Id, leader.Name);
                    copy.Closing = true;
                    return false;
                }

                // the warp cannot be made (no core for the entry): this one stays, and its place goes
                real.RemovePlace(member.Player.Id);
                logger.LogWarning("Dungeon {Id}: the warp of {Name} to the entry was refused", dungeon.Id, member.Name);
            }
        }

        WaitAfterEntry(account, now, went: true); // only an entry that went begins the leader's full wait
        if (dungeon.Entry.ShutSeconds is { } shut) _shut[WaitKey(dungeon)] = clock.Advance(now, TimeSpan.FromSeconds(shut));
        _ = TakeAtEntryAsync(leader, dungeon, copy, made, toll); // everything is taken before it first waits, in this tick
        logger.LogInformation("Dungeon {Id}: copy {Number} for {Count} players of owner {Owner}", dungeon.Id, copy.Number, made.Count, owner);
        return true;
    }

    /// <summary>
    /// What the entry takes and the wait it begins, only of those who are on their way up, in one write: the database gets all of it or none.
    /// Nothing waits between the check and this, so what was there is there
    /// </summary>
    private async Task TakeAtEntryAsync(PlayerEntity leader, DungeonFile dungeon, Map copy, List<PlayerEntity> made, ItemInstance? toll)
    {
        var (takes, wait) = (dungeon.Entry.Takes, dungeon.Entry.Wait);
        if ((takes is null && wait is null && toll is null) || !made.Exists(m => m.WarpTo is not null)) return;
        var account = leader.Connection.AccountId ?? Guid.Empty; // read now: the session may be gone when the write ends
        using var unit = leader.BeginWriteUnit();
        // the thing dragged onto the object of an open floor (M8): one of that very stack. Checked just before; still, without it nobody goes
        if (toll is not null && !leader.SpendOne(toll))
        {
            logger.LogError("Dungeon {Id}: the item {Item} of the floor was not taken from {Name}: copy {Number} closes", dungeon.Id, toll.ItemId, leader.Name, copy.Number);
            copy.Closing = true;
            WaitAfterEntry(account, clock.Now, went: false);
            _shut.Remove(WaitKey(dungeon));
            return;
        }

        foreach (var member in made)
        {
            var going = member.WarpTo is not null;
            if (!going) continue; // never the leader who pays for all: nobody goes then
            if (takes is not null && (!takes.LeaderOnly || member == leader) && member.Spend(takes.Item, takes.Count) is var took && took < takes.Count)
                logger.LogError("Dungeon {Id}: the entry took {Took} of {Count} of the item {Item} from {Name}", dungeon.Id, took, takes.Count, takes.Item, member.Name); // cannot happen: checked just before
            if (wait is null || (dungeon.Entry.LeaderWaits && member != leader)) continue;
            SaveWait(member, dungeon, NowMinutes()); // saved from the start: a server that stops cannot give the entry back
            if (dungeon.Entry.WaitMinutes is not null) (copy.Rules as DungeonRun)?.Went.Add(member.Player.Id);
        }

        try
        {
            await unit.CommitAsync();
        }
        catch (WriteBehindStoppedException)
        {
            // the server is stopping: the copy goes with it
        }
        catch (Exception e)
        {
            // refused, or not known whether it was written (the queue ends the sessions in both), or a fault: the run ends too, or they
            // would come back to it with what it was to take. Nothing is given back in memory: the next login reads the database
            logger.LogError(e, "Dungeon {Id}: what the entry of copy {Number} took was not written, or may not have been: the copy closes", dungeon.Id, copy.Number);
            (copy.Rules as DungeonRun)?.Went.Clear(); // the run that never was begins no wait
            copy.Closing = true;
            WaitAfterEntry(account, clock.Now, went: false);
            _shut.Remove(WaitKey(dungeon)); // an entry that did not happen shuts nothing
        }
    }

    /// <summary>Files that share the count of the day's prizes (one cave, a guard in each kingdom) share the wait too</summary>
    private static string WaitKey(DungeonFile dungeon) => dungeon.Prize?.CountKey(dungeon.Id) ?? dungeon.Id;

    internal void SaveWait(PlayerEntity player, DungeonFile dungeon, int minutes)
    {
        if (player.GetQuestInstance<Quest.DungeonQuest>() is not { } quest)
        {
            ((World.World)world).OnceAtNextLogin(player.Player.Id, WaitKey(dungeon), next => SaveWait(next, dungeon, minutes)); // his quests are not there now
            return;
        }

        if (PrizeBook.WentAfter(quest.State, WaitKey(dungeon), minutes)) return; // an old one kept for this login does not shorten a newer wait
        if (!PrizeBook.WentIn(quest.State, WaitKey(dungeon), minutes))
            logger.LogWarning("Dungeon {Id}: the wait of {Name} was not saved: no room in his quest state", dungeon.Id, player.Name);
    }

    /// <summary>A character's place ended, by whatever road: with <c>entry.waitMinutes</c> the wait is counted again from now</summary>
    private void Left(DungeonRun run, uint character)
    {
        var (now, dungeon) = (NowMinutes(), run.File);
        ((World.World)world).NowOrAtLogin(character, player => SaveWait(player, dungeon, now));
    }

    private int NowMinutes() => (int)(_time.GetUtcNow().ToUnixTimeSeconds() / 60);

    private string NameOfItem(uint item) => items?.GetItem(item)?.TranslatedName ?? item.ToString(System.Globalization.CultureInfo.InvariantCulture);

    private static List<PlayerEntity>? Members(World.World real, PlayerEntity leader, DungeonFile dungeon)
    {
        var entry = dungeon.Entry;
        var members = new List<PlayerEntity>();
        if (leader.Party is { } party)
        {
            if (party.LeaderId != leader.Player.Id)
            {
                leader.SendText(Texts.Dungeons.NotLeader);
                return null;
            }

            foreach (var member in party.Members)
            {
                if (real.GetPlayerByPid(member.Id) is not PlayerEntity { LeftTheGame: false } online)
                {
                    leader.SendText(Texts.Dungeons.NotOnline, member.Name);
                    return null;
                }

                members.Add(online);
            }
        }
        else
        {
            members.Add(leader);
        }

        if (members.Count < entry.MinPlayers || members.Count > entry.MaxPlayers)
        {
            leader.SendText(Texts.Dungeons.Members, entry.MinPlayers, entry.MaxPlayers);
            return null;
        }

        return members;
    }

    private static bool HasLevel(PlayerEntity player, DungeonEntry entry) =>
        player.GetPoint(EPoint.LEVEL) is var level && level >= entry.MinLevel && level <= entry.MaxLevel;

    private static bool HasQuest(PlayerEntity player, DungeonEntry entry) =>
        entry.NeedsQuest is not { } needed || player.Quests.Values.Any(q => q is Quest.Quest { State.Name: "done" } done && done.State.QuestId == needed);

    /// <summary>What a character lacks for himself, whoever he goes with: the level, the quest, the wait. True: the leader is told the first</summary>
    private bool LacksOnHisOwn(PlayerEntity member, PlayerEntity leader, DungeonFile dungeon)
    {
        var entry = dungeon.Entry;
        if (!HasLevel(member, entry))
        {
            leader.SendText(Texts.Dungeons.Level, member.Name, entry.MinLevel, entry.MaxLevel);
        }
        else if (!HasQuest(member, entry))
        {
            var needed = entry.NeedsQuest!;
            // by its name when it has a title: one without a title is not on any page of his
            var quest = member.Quests.Values.OfType<Quest.Quest>().FirstOrDefault(q => q.State.QuestId == needed);
            var title = quest?.Files?.Find(needed, "title");
            if (title is null) leader.SendText(Texts.Dungeons.NeedsQuest, member.Name);
            // no state: never accepted
            else leader.SendText(quest!.State.Name.Length == 0 ? Texts.Dungeons.NeedsQuestNotTaken : Texts.Dungeons.NeedsQuestNamed, member.Name, title.Format(leader.Language));
        }
        // with everyHoursFor "leader" only who starts waits: a member who clicks is told he is not the leader
        else if (entry.Wait is { } wait && (!entry.LeaderWaits || (member == leader && (leader.Party is null || leader.Party.LeaderId == leader.Player.Id))) &&
                 member.GetQuestInstance<Quest.DungeonQuest>() is { } waits &&
                 PrizeBook.MinutesToWait(waits.State, WaitKey(dungeon), wait, NowMinutes()) is > 0 and var left)
        {
            leader.SendText(Texts.Dungeons.NotYet, member.Name, left / 60, left % 60);
        }
        else
        {
            return false;
        }

        return true;
    }

    private bool Ready(World.World real, PlayerEntity member, PlayerEntity leader, Map map, DungeonFile dungeon, bool fromStone = false, bool anywhere = false)
    {
        var entry = dungeon.Entry;
        var deadToo = fromStone && dungeon.SharedFloor!.WholeFloor; // the whole floor takes its dead up
        if (LacksOnHisOwn(member, leader, dungeon)) return false;

        if (member.SpawnedOn != map || (!anywhere && (Math.Abs(member.PositionX - leader.PositionX) > MemberRange ||
                 Math.Abs(member.PositionY - leader.PositionY) > MemberRange)))
        {
            leader.SendText(Texts.Dungeons.TooFar, member.Name);
        }
        else if (member.Dead && !deadToo)
        {
            leader.SendText(Texts.Dungeons.Dead, member.Name);
        }
        else if (member.GetQuestInstance<Quest.DungeonQuest>() is { } due && PrizeBook.Due(due.State) == dungeon.Id)
        {
            leader.SendText(Texts.Dungeons.PrizeWaiting, member.Name); // the prize of this dungeon waits: one at a time, so a second is never counted over it
            _ = RunOnTheTickAsync(() => ClaimAsync(member)); // and the try is made now, so the next talk to the guard finds it given if the bag has room
        }
        else if (member.CopyPlace is not null || real.PlaceOf(member.Player.Id) is not null)
        {
            leader.SendText(Texts.Dungeons.AlreadyIn, member.Name);
        }
        else if (member.WhyNot(Activity.Dungeon, deadToo: deadToo) is not null || member.WarpTo is not null)
        {
            leader.SendText(Texts.Dungeons.Busy, member.Name);
        }
        else if (member.WhyNotTravel(afterFight: !fromStone, afterPlayerFight: fromStone, deadToo: deadToo) is { } why)
        {
            // the question of a portal and of the teleporter for every member (a duel, an enemy of a war in sight, a hit in the last seconds, the wait
            // between two travels): the guard is an NPC, so the way in is no escape from a fight. A guild war alone does not refuse, an enemy in sight does
            leader.SendText(Texts.Dungeons.MemberWhy, member.Name, why.Text?.Format(leader.Language, why.Argument) ?? Texts.Dungeons.Busy.Format(leader.Language, member.Name));
        }
        else if (entry.Takes is { } takes && (member == leader || !takes.LeaderOnly) && member.SpendableOf(takes.Item) < takes.Count)
        {
            leader.SendText(Texts.Dungeons.Lacks, member.Name, takes.Count, NameOfItem(takes.Item));
        }
        else
        {
            if (member.GetQuestInstance<Quest.DungeonQuest>() is { } other && PrizeBook.Due(other.State) is not null)
            {
                member.SendText(Texts.Dungeons.PrizeReminder); // the prize of another dungeon waits: this one is open, and the try to give it is made now
                _ = RunOnTheTickAsync(() => ClaimAsync(member));
            }

            return true;
        }

        return false;
    }

    /// <summary>The address as one text for the limit of copies: an IPv4 address and the same one mapped to IPv6 are one; null when there is none</summary>
    internal static string? AddressOf(System.Net.IPAddress? address) =>
        address is null ? null : (address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address).ToString();

    private bool Begin(PlayerEntity leader, DungeonFile dungeon, List<PlayerEntity> members, ServerTimestamp now)
    {
        var seconds = options.Value.Dungeons.ConsentSeconds;
        var waiting = new Waiting(leader, dungeon, leader.Party!.Id, now, TimeSpan.FromSeconds(seconds));
        foreach (var member in members) waiting.Members.Add(new Asked(member, member == leader ? Answer.Yes : Answer.Pending));
        _waiting.Add(waiting);
        leader.SendText(Texts.Dungeons.Asking, seconds);
        foreach (var asked in waiting.Members.ToList())
        {
            if (asked.Answer == Answer.Pending) _ = AskSafelyAsync(waiting, asked);
        }

        return true;
    }

    /// <summary>The question, with what it does not expect logged and counted as a "no" (nothing is lost without a line in the log)</summary>
    private async Task AskSafelyAsync(Waiting waiting, Asked asked)
    {
        try
        {
            await AskAsync(waiting, asked);
        }
        catch (OperationCanceledException)
        {
            // the entry ended: nothing to say
        }
        catch (Exception e)
        {
            logger.LogError(e, "Dungeon {Id}: the question to {Name} failed", waiting.Dungeon.Id, asked.Player.Name);
            asked.Answer = Answer.No;
        }
    }

    /// <summary>The question of the dialogue of a member. The answer comes on the tick, from the packet of the client</summary>
    private static async Task AskAsync(Waiting waiting, Asked asked)
    {
        if (asked.Player.GetQuestInstance<Quest.InternalQuest>() is not { } quest)
        {
            asked.Answer = Answer.No; // nothing to ask with: the same as a refusal
            return;
        }

        asked.Quest = quest;
        var language = asked.Player.Language;
        var answer = await quest.AskAsync([Texts.Dungeons.AskLine.Format(language, waiting.Leader.Name, waiting.Dungeon.NameIn(language))],
            Texts.Dungeons.AskEnter.Format(language), Texts.Dungeons.AskRefuse.Format(language));
        if (answer is not { } chosen)
        {
            // cancelled (death, warp, logout, or the end of the entry): the same as a refusal at once, the leader does not wait out the time
            if (asked.Answer == Answer.Pending) asked.Answer = Answer.No;
            return;
        }

        asked.Answer = chosen == Quest.QuestionAnswer.Yes ? Answer.Yes : Answer.No;
        quest.EndQuest(); // the window goes, and an open dialogue is not a "window" at the entry
    }

    /// <summary>Once a tick: an entry that waits goes in when all said yes, and ends when somebody said no, did not answer in time, or things changed</summary>
    private void UpdateWaiting(TickContext ctx)
    {
        for (var i = _waiting.Count - 1; i >= 0; i--)
        {
            var waiting = _waiting[i];
            if (Verdict(waiting, ctx.Timestamp) is not { } over) continue;
            _waiting.RemoveAt(i);
            if (over.Go)
            {
                // everything is asked again: the answers took time (a window opened, somebody walked away)
                if (Check(waiting.Leader, waiting.Dungeon, ctx.Timestamp, out var members, saidYes: true)) Go(waiting.Leader, waiting.Dungeon, members, ctx.Timestamp);
                else Wait(waiting.Leader, ctx.Timestamp);
            }
            else
            {
                Cancel(waiting, over.Text!, over.Name, ctx.Timestamp);
            }
        }
    }

    private (bool Go, Pallasite.API.Text? Text, string Name)? Verdict(Waiting waiting, ServerTimestamp now)
    {
        var leader = waiting.Leader;
        // somebody who joined the party since the question was asked was not asked: nobody goes in (the leader reads it)
        if (leader.Party is { } now0 && now0.Members.Any(m => waiting.Members.All(a => a.Player.Player.Id != m.Id)))
            return (false, Texts.Dungeons.PartyChanged, leader.Name);
        foreach (var asked in waiting.Members)
        {
            var p = asked.Player;
            if (p.LeftTheGame || p.Map is null || p.WarpTo is not null || p.CopyPlace is not null) return (false, Texts.Dungeons.Left, p.Name);
            if (p.Dead) return (false, Texts.Dungeons.Died, p.Name);
            if (p.LastFightAt != asked.FightAt) return (false, Texts.Dungeons.Fought, p.Name);
            if (leader.Party is not { } party || party.Id != waiting.PartyId || p.Party?.Id != waiting.PartyId || party.LeaderId != leader.Player.Id ||
                !party.Members.Any(m => m.Id == p.Player.Id))
            {
                return (false, Texts.Dungeons.PartyChanged, p.Name);
            }

            if (asked.Answer == Answer.No) return (false, Texts.Dungeons.Refused, p.Name);
        }

        if (waiting.Members.All(a => a.Answer == Answer.Yes)) return (true, null, "");
        return clock.ElapsedBetween(waiting.Start, now) >= waiting.Time
            ? (false, Texts.Dungeons.NoAnswer, waiting.Members.First(a => a.Answer == Answer.Pending).Player.Name)
            : null;
    }

    private void Cancel(Waiting waiting, Pallasite.API.Text text, string name, ServerTimestamp now)
    {
        foreach (var asked in waiting.Members)
        {
            if (asked.Answer == Answer.Pending) asked.Quest?.CloseAsk(); // the window of whoever did not answer goes
            if (!asked.Player.LeftTheGame) asked.Player.SendText(text, name);
        }

        Wait(waiting.Leader, now);
    }

    /// <summary>The leader waits <c>RefusalWaitSeconds</c> after every question that ended without an entry (a no, silence, a change): he cannot open a window for every member again at once</summary>
    private void Wait(PlayerEntity leader, ServerTimestamp now) =>
        _refusedUntil[leader.Player.Id] = clock.Advance(now, TimeSpan.FromSeconds(options.Value.Dungeons.RefusalWaitSeconds));


    // The prize (docs/design/dungeons/instances.md section 4). The win notes who took part and has a place; each of them is counted once, as soon as
    // he is online and can receive, until PrizeWaitOf after the win. Counting is one write unit (the experience, the day, the count,
    // the draw and the state "due"); giving is another (the items, the yang and the state "free"), and it is tried again at the guard
    // as long as it does not fit. A stop between the two leaves "due" saved, and nothing is counted twice because the count is in the first.

    /// <summary>For tests: who is owed a prize now</summary>
    internal IReadOnlyList<uint> OwedCharacters => [.. _owed.Where(o => !o.Done).Select(o => o.Character)];

    /// <summary>The prize of who is away at the win waits at least as long as his place would have, never above 30 minutes</summary>
    private int PrizeWaitOf(DungeonFile file) => Math.Min(1800, Math.Max(options.Value.Dungeons.PrizeWaitSeconds, file.AbsentSeconds ?? options.Value.Dungeons.AbsentSeconds));

    internal void Won(DungeonRun run)
    {
        if (run.File.Prize is null) return;
        var now = clock.Now;
        var until = clock.Advance(now, TimeSpan.FromSeconds(PrizeWaitOf(run.File)));
        foreach (var place in run.Places())
        {
            var id = place.CharacterId; // a place is the right to be in the copy: who left it before the win has none
            // acted (damage, a heal, a blessing given) in the share of the phases that ran with him inside: else no experience, no prize, and the day is not used
            if (place.PhasesActed < 1 || place.PhasesActed * 100 < place.PhasesRan * options.Value.Dungeons.PrizeActPercent)
            {
                // told why, with the numbers: the phases he took part in, the phases there were, and how many were needed
                var needed = Math.Max(1, (place.PhasesRan * options.Value.Dungeons.PrizeActPercent + 99) / 100);
                if (run.PlayerOf(id) is { LeftTheGame: false } weak) weak.SendText(Texts.Dungeons.PrizeNotEnough, place.PhasesActed, place.PhasesRan, needed);
                continue;
            }

            if (run.OutOfDeaths(id))
            {
                if (run.PlayerOf(id) is { LeftTheGame: false } out1) out1.SendText(Texts.Dungeons.PrizeOutOfDeaths);
                continue;
            }

            _owed.Add(new Owed(run, id, until) { Next = now });
        }
    }

    /// <summary>Once a tick while a prize is owed: who is online and free is counted now, the others are asked again every second until the wait ends</summary>
    private void PayOwed(TickContext ctx)
    {
        for (var i = _owed.Count - 1; i >= 0; i--)
        {
            var owed = _owed[i];
            // past the wait: dropped, unless he is connected (a dead one who has not restarted, a reward that waits for the database) and not counted yet
            var connected = owed.Run.PlayerOf(owed.Character) is { LeftTheGame: false };
            if (owed.Done || (ctx.ElapsedSince(owed.Until) > TimeSpan.Zero && !connected))
            {
                if (owed.Busy) continue;
                if (!owed.Done) logger.LogInformation("Dungeon {Id}: the win of character {Character} was not counted: he was away for {Seconds} s", owed.Run.File.Id, owed.Character, PrizeWaitOf(owed.Run.File));
                _owed.RemoveAt(i);
                continue;
            }

            if (owed.Busy || ctx.ElapsedSince(owed.Next) < TimeSpan.Zero) continue;
            owed.Next = clock.Advance(ctx.Timestamp, owed.Retry(options.Value.Dungeons.ClaimTries));
            if (owed.Run.PlayerOf(owed.Character) is not { LeftTheGame: false } player) continue; // away: it is asked again when he is back
            owed.Busy = true;
            _ = RunOnTheTickAsync(() => PayAsync(owed, player));
        }
    }

    private async Task PayAsync(Owed owed, PlayerEntity player)
    {
        try
        {
            var settings = options.Value.Dungeons;
            if (!DungeonDay.TryParseStart(settings.DayStart, out var start)) start = new TimeOnly(6, 0); // the options were validated at the start
            var today = DungeonDay.Of(_time.GetUtcNow(), TimeZoneInfo.FindSystemTimeZoneById(settings.TimeZone), start);
            if (player.GetQuestInstance<Quest.DungeonQuest>() is not { } quest || owed.Run.File.Prize is not { } prize)
            {
                owed.Done = true;
                return;
            }

#pragma warning disable CA5394 // the draw of a prize is a game draw, saved with the count so that it is the same later
            if (PrizeBook.Due(quest.State) is not null)
            {
                var tries = settings.ClaimTries;
                if (owed.Failures < tries)
                {
                    var told = owed.Told;
                    owed.Told = true;
                    var failed = false;
                    try
                    {
                        failed = await ClaimAsync(player, !told); // "make room" once for each owed win, not every second
                    }
#pragma warning disable CA1031 // any failure of the claim is counted: the exception is logged
                    catch (Exception e)
#pragma warning restore CA1031
                    {
                        failed = true;
                        logger.LogWarning(e, "Dungeon {Id}: the prize that waits for the character {Character} could not be given", owed.Run.File.Id, owed.Character);
                    }

                    if (failed && ++owed.Failures >= tries)
                        logger.LogError("Dungeon {Id}: the prize that waits for the character {Character} failed {Tries} times: the server stops trying every second; he gets it when he talks to the guard", owed.Run.File.Id, owed.Character, tries);
                }
            }

            // a prize of another dungeon waits: it is given first, if it fits
            owed.Done = true; // before the grant: whatever goes wrong after the commit must not give it twice
            var (result, counted) = await quest.WinAsync(owed.Run.File.Id, prize, today, Dice.Next(1, int.MaxValue));
#pragma warning restore CA5394
            if (result is Quest.QuestRewardResult.Busy or Quest.QuestRewardResult.Unavailable)
            {
                owed.Done = false; // not now: asked again in a second, for as long as he is connected
                return;
            }

            if (result != Quest.QuestRewardResult.Granted) return;
            if (counted)
            {
                if (prize.Experience > 0) player.SendText(Texts.Dungeons.PrizeExperience, prize.Experience);
                await ClaimAsync(player);
            }
            else if (prize.OverLimitExperience > 0) player.SendText(Texts.Dungeons.PrizeCapped, prize.OverLimitExperience);
            else player.SendText(Texts.Dungeons.PrizeCappedNone);
        }
        catch (DeadLetterException e)
        {
            // the session ended: the write was refused, nothing was counted, and he is asked again if he is back in the wait
            owed.Done = false;
            logger.LogWarning(e, "Dungeon {Id}: the prize of the character {Character} was not written", owed.Run.File.Id, owed.Character);
        }
#pragma warning disable CA1031 // anything else may have happened after the commit: it is not asked again (it could be given twice), and the log says it was not clear
        catch (Exception e)
#pragma warning restore CA1031
        {
            // before the count was begun (the claim of an earlier prize) nothing of this win moved: it is asked again. After, it may have been written
            if (owed.Done) logger.LogWarning(e, "Dungeon {Id}: the win of the character {Character} failed in a way that does not say if it was written: it is not asked again", owed.Run.File.Id, owed.Character);
            else logger.LogWarning(e, "Dungeon {Id}: the prize that waited for the character {Character} failed before his win was counted: the win is asked again", owed.Run.File.Id, owed.Character);
        }
        finally
        {
            owed.Busy = false;
        }
    }

    /// <summary>What a prize gave, in words: "2 x Name, 5000 yang"</summary>
    private string Describe(uint yang, IReadOnlyList<PrizeItem> drawn, Language language)
    {
        var numbers = TextFormat.For(language); // the separator of the player's language, as in every text
        var parts = new List<string>(drawn.Count + 1);
        foreach (var item in drawn) parts.Add(string.Format(numbers, "{0} x {1}", item.Count, items?.GetItem(item.Item)?.TranslatedName ?? item.Item.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        if (yang > 0) parts.Add(string.Format(numbers, "{0} yang", yang));
        return parts.Count == 0 ? "-" : string.Join(", ", parts);
    }

    /// <summary>Gives the prize that waits, drawn from the saved seed, so a full bag that comes back gets what it was drawn the first time</summary>
    internal async Task<bool> ClaimAsync(PlayerEntity player, bool tell = true)
    {
        if (player.LeftTheGame || player.GetQuestInstance<Quest.DungeonQuest>() is not { } quest || PrizeBook.Due(quest.State) is not { } id) return false;
        var prize = PrizeOf(id); // a dungeon that is off still gives what waits; one that no file has gives nothing, and the state is freed
        var drawn = prize?.Draw(PrizeBook.SeedOf(quest.State)) ?? [];
        try
        {
            var result = await quest.ClaimAsync(prize?.Yang ?? 0, drawn);
            if (result == Quest.QuestRewardResult.Granted) player.SendText(Texts.Dungeons.PrizeGiven, Describe(prize?.Yang ?? 0, drawn, player.Language));
            else if (tell && result is Quest.QuestRewardResult.NoSpace or Quest.QuestRewardResult.TooMuchGold) player.SendText(Texts.Dungeons.PrizeNoRoom);
        }
        catch (DeadLetterException e)
        {
            logger.LogWarning(e, "Dungeon {Id}: the prize of {Name} was not written", id, player.Name);
            return true; // refused: counted by whoever tries again by itself
        }

        return false;
    }

    /// <summary>
    /// At the stop of the server, on the tick thread after the last tick: a line for each win that was owed and was not counted (the list lives in
    /// memory, so it is lost). Writing them would mean the quest write of a player the server is saving at the same time: not done here.
    /// Returns how many.
    /// </summary>
    public int Stop()
    {
        var lost = 0;
        foreach (var owed in _owed.ToArray())
        {
            if (owed.Done) continue;
            lost++;
            logger.LogWarning("Dungeon {Id}: the win of the character {Character} was owed and not counted when the server stopped", owed.Run.File.Id, owed.Character);
        }

        return lost;
    }

    /// <summary>Every tick: the copies that were made for a dungeon are told that the end is near, and closed at the end of their longest life</summary>
    internal void Update(TickContext ctx)
    {
        if (_waiting.Count > 0) UpdateWaiting(ctx);
        if (_owed.Count > 0) PayOwed(ctx);
        if (_stones.Count > 0) UpdateStones(ctx);
        for (var i = _running.Count - 1; i >= 0; i--)
        {
            var running = _running[i];
            if (running.Copy.Closing)
            {
                _running.RemoveAt(i); // closed by someone else, or by us a moment ago: the world takes it from here
                continue;
            }

            if (running.Step(ctx))
            {
                if (running.Broken is { } broken) logger.LogError("Dungeon {Id}: the copy was closed, nobody lost a day or a death: {Why}", running.File.Id, broken);
                _running.RemoveAt(i);
            }
        }

        TellOthers(ctx);
        if (_mayMakeFrom.Count > 256) PruneLastMade(ctx);
        if (_refusedUntil.Count > 256) PruneRefused(ctx);
    }

    // its own method, as PruneLastMade: a lambda that captures ctx makes the compiler allocate its closure when Update begins, on every tick, in any tier
    private void PruneRefused(TickContext ctx)
    {
        foreach (var id in _refusedUntil.Where(r => ctx.ElapsedSince(r.Value) >= TimeSpan.Zero).Select(r => r.Key).ToList()) _refusedUntil.Remove(id);
    }

    private void PruneLastMade(TickContext ctx)
    {
        foreach (var account in _mayMakeFrom.Where(a => ctx.ElapsedSince(a.Value) >= TimeSpan.Zero).Select(a => a.Key).ToList()) _mayMakeFrom.Remove(account);
    }
}
