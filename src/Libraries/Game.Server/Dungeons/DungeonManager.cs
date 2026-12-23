using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Pallasite.API;
using Pallasite.API.Core.Timekeeping;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.World;
using Pallasite.Game.Extensions;
using Pallasite.Game.World;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.Dungeons;

/// <summary>
/// The dungeons of the data folder (<c>dungeons/*.json</c>) and the way into them: the leader talks to the guard, every member is checked in one
/// step of the tick, a copy is made, each one gets a place and a warp to the entry (docs/design/instances.md). With no file nothing of this exists
/// for a player. Everything but the reading of the files runs on the tick.
/// </summary>
internal sealed class DungeonManager(ILogger<DungeonManager> logger, IFileProvider files, IWorld world, IOptions<GameOptions> options,
    ServerClock clock, SimulationThread? simulation = null, IMonsterManager? monsters = null) : ILoadable, IDungeonGuards, IOnlyCopied
{
    /// <summary>How far from the leader a member may be to go in with him, in game units</summary>
    internal const int MemberRange = 3000;

    /// <summary>How far from the guard the player may click, as a shop (the original's)</summary>
    internal const int GuardRange = 1000;

    private readonly Dictionary<string, DungeonFile> _byId = new();
    private Dictionary<uint, DungeonFile> _byNpc = new();
    private readonly List<DungeonRun> _running = [];
    private readonly Dictionary<Guid, ServerTimestamp> _lastMade = new();

    /// <summary>For tests: the dice that draw the number of kills of a phase</summary>
    internal Random Dice { get; set; } = Random.Shared;

    internal DungeonRun? RunOf(Map copy) => _running.FirstOrDefault(r => r.Copy == copy);

    internal int Count => _byId.Count;

    internal DungeonFile? GetByNpc(uint npc) => _byNpc.GetValueOrDefault(npc);

    internal DungeonFile? Get(string id) => _byId.GetValueOrDefault(id);

    internal int RunningCount => _running.Count;

    /// <summary>
    /// The base map of a dungeon only exists to be copied: no portal and no NPC takes anybody there, the guard does. A map that is also the
    /// guard's (the party gathers on it) stays open. Read after the files are, which is before the maps enter the world
    /// </summary>
    public bool IsOnlyCopied(string mapName) => _onlyCopied.Contains(mapName);

    public (string Map, int X, int Y)? ExitOf(string mapName) =>
        _byId.Values.Where(d => string.Equals(d.Map, mapName, StringComparison.OrdinalIgnoreCase)).OrderBy(d => d.Id, StringComparer.Ordinal)
            .Select(d => ((string Map, int X, int Y)?)(d.Exit.Map, d.Exit.X, d.Exit.Y)).FirstOrDefault();

    private HashSet<string> _onlyCopied = new(StringComparer.OrdinalIgnoreCase); // built once, by Set

    /// <summary>For tests: the dungeons that were read, instead of the folder</summary>
    internal void Set(IEnumerable<DungeonFile> dungeons)
    {
        _byId.Clear();
        var byNpc = new Dictionary<uint, DungeonFile>();
        foreach (var dungeon in dungeons)
        {
            _byId.Add(dungeon.Id, dungeon);
            byNpc.Add(dungeon.Entry.Npc, dungeon);
        }

        _byNpc = byNpc;
        var guards = _byId.Values.Select(d => d.GuardMap).ToHashSet(StringComparer.OrdinalIgnoreCase);
        _onlyCopied = _byId.Values.Select(d => d.Map).Where(m => !guards.Contains(m)).ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    public async Task LoadAsync(CancellationToken token = default)
    {
        var loaded = new List<DungeonFile>();
        var folder = files.GetDirectoryContents("dungeons");
        if (folder.Exists)
        {
            foreach (var info in folder.Where(f => !f.IsDirectory && f.Name.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                         .OrderBy(f => f.Name, StringComparer.Ordinal))
            {
                string text;
                try
                {
                    await using var stream = info.CreateReadStream();
                    using var reader = new StreamReader(stream);
                    text = await reader.ReadToEndAsync(token);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    // any other error of a Loadable is only logged, and then no map counts as copied only: a file that cannot be read stops the start
                    throw new FatalLoadException($"dungeons/{info.Name}: the file cannot be read: {e.Message}");
                }

                var file = DungeonFile.Parse(info.Name, text);
                if (loaded.Any(d => d.Id == file.Id)) throw new FatalLoadException($"dungeons/{info.Name}: the id {file.Id} is in another file");
                if (loaded.FirstOrDefault(d => d.Entry.Npc == file.Entry.Npc) is { } same)
                    throw new FatalLoadException($"dungeons/{info.Name}: the guard {file.Entry.Npc} is the guard of {same.Id} already");
                loaded.Add(file);
            }
        }

        Set(loaded);
        if (loaded.Count > 0) logger.LogInformation("{Count} dungeons: {Ids}", loaded.Count, string.Join(", ", loaded.Select(d => d.Id)));
    }

    /// <summary>
    /// What only the world can say, checked once it is loaded, so the start stops and not the first party: the maps exist on this process, the
    /// entry and the exit are inside them, on ground that can be walked.
    /// </summary>
    internal void Validate(IWorld loaded)
    {
        foreach (var dungeon in _byId.Values)
        {
            Local(loaded, dungeon.GuardMap, dungeon, "entry.map");
            var map = Local(loaded, dungeon.Map, dungeon, "map");
            if (dungeon.ExperiencePercent > 100) logger.LogWarning("dungeons/{Dungeon}: experiencePercent {Percent} is above 100: a dungeon that is faster than the open field is farmed", dungeon.Id, dungeon.ExperiencePercent);
            var entry = Corner(map, dungeon.Entry.X, dungeon.Entry.Y);
            CheckGround(map, entry, dungeon, "entry");
            var exitMap = Local(loaded, dungeon.Exit.Map, dungeon, "exit.map");
            if (IsOnlyCopied(dungeon.Exit.Map))
                throw new FatalLoadException($"dungeons/{dungeon.Id}: the exit is on {dungeon.Exit.Map}, which is the base map of a dungeon: nobody can be sent there");
            CheckGround(exitMap, Corner(exitMap, dungeon.Exit.X, dungeon.Exit.Y), dungeon, "exit");
            for (var i = 0; i < dungeon.PhaseList.Count; i++)
            {
                var phase = dungeon.PhaseList[i];
                CheckGround(map, Corner(map, phase.At.X, phase.At.Y), dungeon, $"phases[{i}].at");
                if (loaded is World.World real)
                {
                    foreach (var (what, list) in new[] { ("spawn", phase.Spawn), ("waves.spawn", phase.Waves?.Spawn) })
                    {
                        var size = (list ?? []).Sum(s => DungeonRun.SizeOf(real, s));
                        if (size > DungeonFile.MaxMonstersAtOnce)
                            throw new FatalLoadException($"dungeons/{dungeon.Id}: phases[{i}].{what} puts {size} monsters (the groups counted): at most {DungeonFile.MaxMonstersAtOnce}");
                    }

                    // each phase can end: a wave waits for room for the whole of it, and kills are only counted from what is put
                    var wave = (phase.Waves?.Spawn ?? []).Sum(s => DungeonRun.SizeOf(real, s));
                    if (phase.Waves is { } w && wave > w.MaxAlive)
                        throw new FatalLoadException($"dungeons/{dungeon.Id}: phases[{i}].waves puts {wave} monsters at once and allows {w.MaxAlive} alive: no wave would ever come");
                    if (phase.Waves is null && phase.Until.Kind == PhaseEnd.EndKind.Kills)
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
                    if (together > DungeonFile.MaxMonstersAtOnce)
                        throw new FatalLoadException($"dungeons/{dungeon.Id}: phases[{i}] and what its boss calls are {together} monsters (the groups counted): at most {DungeonFile.MaxMonstersAtOnce}");
                    foreach (var t in called.Where(t => t.Group != 0 && calls.GetGroup(t.Group) is { } g && (g.Leader == phase.Until.Vnum || g.Members.Any(m => m.Id == phase.Until.Vnum))))
                        throw new FatalLoadException($"dungeons/{dungeon.Id}: phases[{i}] has a threshold with the group {t.Group}, which has the boss's own kind");
                }

                if (phase.Waves is { ExperiencePercent: > 100 }) logger.LogWarning("dungeons/{Dungeon}: phases[{Phase}] waves give {Percent} % of the experience: more than the monsters themselves", dungeon.Id, i, phase.Waves.ExperiencePercent);
                if (phase.Waves is { Drops: true }) logger.LogWarning("dungeons/{Dungeon}: phases[{Phase}] has waves that drop: farming them is possible, the time of the copy is the limit", dungeon.Id, i);
                foreach (var t in phase.Thresholds ?? [])
                {
                    if (t.Group != 0 && (loaded as World.World)?.GetGroup(t.Group) is null)
                        throw new FatalLoadException($"dungeons/{dungeon.Id}: phases[{i}] has a threshold with the group {t.Group}, which is not in group.txt");
                    if (t.Group == 0 && monsters is not null && monsters.GetMonster(t.Monster) is null)
                        throw new FatalLoadException($"dungeons/{dungeon.Id}: phases[{i}] has a threshold with the monster {t.Monster}, which is not in mob_proto");
                }

                foreach (var s in (phase.Spawn ?? []).Concat(phase.Waves?.Spawn ?? []))
                {
                    if (s.Group != 0 && (loaded as World.World)?.GetGroup(s.Group) is null)
                        throw new FatalLoadException($"dungeons/{dungeon.Id}: phases[{i}] puts the group {s.Group}, which is not in group.txt");
                    if (s.Group == 0 && monsters is not null && monsters.GetMonster(s.Monster) is null)
                        throw new FatalLoadException($"dungeons/{dungeon.Id}: phases[{i}] puts the monster {s.Monster}, which is not in mob_proto");
                    if (!map.IsPositionInside(Corner(map, s.X, s.Y).X, Corner(map, s.X, s.Y).Y))
                        throw new FatalLoadException($"dungeons/{dungeon.Id}: phases[{i}] puts a monster outside the map {map.Name}");
                }
            }
        }
    }

    private static Map Local(IWorld loaded, string name, DungeonFile dungeon, string what) =>
        loaded.GetMapByName(name) as Map ??
        throw new FatalLoadException($"dungeons/{dungeon.Id}: {what} {name} is not a map of this process (the places live in its memory)");

    internal static (int X, int Y) Corner(Map map, int x, int y) => ((int)map.Position.X + x * 100, (int)map.Position.Y + y * 100);

    private static void CheckGround(Map map, (int X, int Y) at, DungeonFile dungeon, string what)
    {
        if (!map.IsPositionInside(at.X, at.Y))
            throw new FatalLoadException($"dungeons/{dungeon.Id}: the {what} is outside the map {map.Name}");
        if (map.IsAttr(new Coordinates((uint)at.X, (uint)at.Y), EMapAttributes.BLOCK | EMapAttributes.OBJECT))
            throw new FatalLoadException($"dungeons/{dungeon.Id}: the {what} is on ground that cannot be walked");
    }

    /// <summary>A click on an NPC: true when it is the guard of a dungeon (the caller does not look for a quest then). It runs on the tick</summary>
    public bool Talks(IEntity npc, IPlayerEntity player)
    {
        if (player is not PlayerEntity entity) return false;
        if (npc is not MonsterEntity { Proto.Type: EEntityType.NPC }) return false; // a monster of the same vnum is no guard
        if (!_byNpc.TryGetValue(npc.EntityClass, out var dungeon)) return false;
        if (npc.Map != entity.Map || entity.DistanceTo(npc) > GuardRange)
        {
            entity.SendText(Texts.Dungeons.GuardFar);
            return true; // the guard's, and too far to talk: no quest of it either
        }

        _ = RunOnTheTickAsync(() =>
        {
            Talk(entity, dungeon);
            return Task.CompletedTask;
        });
        return true;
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
    }

    /// <summary>The whole entry, in one step of the tick with no await: check everybody, make the copy, give the places, warp. Nothing is half done</summary>
    internal bool TryEnter(PlayerEntity leader, DungeonFile dungeon)
    {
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

        var members = Members(real, leader, dungeon);
        if (members is null) return false;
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
        if (_running.Count(r => r.Account == account && !r.Copy.Closing) >= options.Value.Dungeons.MaxLivePerAccount)
        {
            leader.SendText(Texts.Dungeons.TooManyOpen);
            return false;
        }

        var now = clock.Now;
        var every = TimeSpan.FromSeconds(options.Value.Dungeons.EntryEverySeconds);
        if (_lastMade.TryGetValue(account, out var last) && clock.ElapsedBetween(last, now) < every)
        {
            leader.SendText(Texts.Dungeons.TooSoon, (int)Math.Ceiling((every - clock.ElapsedBetween(last, now)).TotalSeconds));
            return false;
        }

        // never 0: a party id, or the character when it goes alone (below zero, so it is never a party's)
        var owner = leader.Party?.Id ?? -(long)leader.Player.Id;
        var copy = real.MakeCopy(dungeon.Map, owner);
        if (copy is null)
        {
            leader.SendText(Texts.Dungeons.NoFreeCopy);
            return false;
        }

        copy.IdleLimit = TimeSpan.FromSeconds(options.Value.Dungeons.EmptySeconds);
        var entry = Corner(copy, dungeon.Entry.X, dungeon.Entry.Y);
        var exitMap = (Map)real.GetMapByName(dungeon.Exit.Map)!;
        var exit = Corner(exitMap, dungeon.Exit.X, dungeon.Exit.Y);
        var made = new List<PlayerEntity>(members.Count);
        foreach (var member in members)
        {
            if (real.Enter(member.Player.Id, copy, entry, exit) is null)
            {
                // nobody goes: what was given is taken back and the copy ends with the places it had
                foreach (var done in made) real.RemovePlace(done.Player.Id);
                copy.Closing = true;
                leader.SendText(Texts.Dungeons.NoFreeCopy);
                return false;
            }

            made.Add(member);
        }

        _lastMade[account] = now;
        var run = new DungeonRun(copy, dungeon, now, account, real, Dice, TimeSpan.FromSeconds(options.Value.Dungeons.WonSeconds));
        copy.Rules = run;
        _running.Add(run);
        foreach (var member in made)
        {
            member.EnterCopy(entry.X, entry.Y);
            if (member.WarpTo is null)
            {
                // the warp cannot be made (no core for the entry): this one stays, and its place goes
                real.RemovePlace(member.Player.Id);
                logger.LogWarning("Dungeon {Id}: the warp of {Name} to the entry was refused", dungeon.Id, member.Name);
            }
        }

        logger.LogInformation("Dungeon {Id}: copy {Number} for {Count} players of owner {Owner}", dungeon.Id, copy.Number, made.Count, owner);
        return true;
    }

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

    private static bool Ready(World.World real, PlayerEntity member, PlayerEntity leader, Map map, DungeonFile dungeon)
    {
        var entry = dungeon.Entry;
        var level = member.GetPoint(EPoint.LEVEL);
        if (level < entry.MinLevel || level > entry.MaxLevel)
        {
            leader.SendText(Texts.Dungeons.Level, member.Name, entry.MinLevel, entry.MaxLevel);
        }
        else if (member.SpawnedOn != map || Math.Abs(member.PositionX - leader.PositionX) > MemberRange ||
                 Math.Abs(member.PositionY - leader.PositionY) > MemberRange)
        {
            leader.SendText(Texts.Dungeons.TooFar, member.Name);
        }
        else if (member.Dead)
        {
            leader.SendText(Texts.Dungeons.Dead, member.Name);
        }
        else if (member.CopyPlace is not null || real.PlaceOf(member.Player.Id) is not null)
        {
            leader.SendText(Texts.Dungeons.AlreadyIn, member.Name);
        }
        else if (!member.CanStartTrade || member.WarpTo is not null || member.MarketBusy)
        {
            leader.SendText(Texts.Dungeons.Busy, member.Name);
        }
        else
        {
            return true;
        }

        return false;
    }

    /// <summary>Every tick: the copies that were made for a dungeon are told that the end is near, and closed at the end of their longest life</summary>
    internal void Update(TickContext ctx)
    {
        for (var i = _running.Count - 1; i >= 0; i--)
        {
            var running = _running[i];
            if (running.Copy.Closing)
            {
                _running.RemoveAt(i); // closed by someone else, or by us a moment ago: the world takes it from here
                continue;
            }

            if (running.Step(ctx)) _running.RemoveAt(i);
        }

        if (_lastMade.Count > 256) PruneLastMade(ctx);
    }

    private void PruneLastMade(TickContext ctx)
    {
        var every = TimeSpan.FromSeconds(options.Value.Dungeons.EntryEverySeconds);
        foreach (var account in _lastMade.Where(a => ctx.ElapsedSince(a.Value) >= every).Select(a => a.Key).ToList()) _lastMade.Remove(account);
    }
}
