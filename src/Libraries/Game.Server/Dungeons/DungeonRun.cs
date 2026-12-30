using Microsoft.Extensions.Logging;
using Pallasite.API;
using Pallasite.API.Core.Timekeeping;
using Pallasite.Game.World;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.Dungeons;

/// <summary>
/// One copy of a dungeon while it lives: its phases, its deaths, the percent of experience and the monsters that give no drops. The map only
/// <b>notes</b> what happens (<see cref="ICopyRules"/>: a kill, a death); <see cref="Step"/> acts on it once at the end of the tick, and looks at the
/// phases <b>before</b> the clock, so the last kill and the end of time in one tick are a win. Everything runs on the tick.
/// </summary>
internal sealed partial class DungeonRun(Map copy, DungeonFile file, ServerTimestamp start, Guid account, World.World world, Random dice, TimeSpan wonTime, TimeSpan? noAct = null, int classes = 4) : ICopyRules, IHealthWatch
{
    /// <summary>The copy waits this long for everybody to come in before the first phase begins</summary>
    internal static readonly TimeSpan GatherTime = TimeSpan.FromSeconds(60);

    public enum Stage { Gathering, Fighting, Resting, Won }

    private readonly HashSet<MonsterEntity> _alive = [];
    private readonly HashSet<MonsterEntity> _first = [];
    private readonly Dictionary<uint, int> _deaths = new();
    private readonly HashSet<(MonsterEntity, int)> _called = [];
    private readonly List<(MonsterEntity, PhaseThreshold)> _calls = [];
    private readonly HashSet<MonsterEntity> _summoned = []; // what a boss or a metin stone called: it is alive and counted, but it is no kill of the phase
    private readonly HashSet<uint> _noDrops = [.. file.NoDrops ?? []];
    private readonly Dictionary<uint, int> _byVnum = new(); // the monsters alive of each vnum: a phase that ends with a boss asks it every tick
    private int _helpPercent = PhaseWaves.DefaultExperiencePercent; // what the monsters of the waves and the calls of this phase give, in percent
    private int _waveSize; // what a wave puts, groups counted: worked out when the phase begins
    private ServerTimestamp _since = start;
    private ServerTimestamp _noActLook = start; // when the time of nobody acting was last looked at
    private TimeSpan _quiet; // nobody acted for this long in the phase under way, with somebody in the copy
    private bool _acted, _noActWarned;
    private long _life; // the life of the monsters put in the phase that runs
    private readonly List<(MonsterEntity Monster, int Place)> _places = []; // trueOne: what was put, and at which place of the file
    private (MonsterEntity Monster, int Place)? _true;
    private readonly List<MonsterEntity> _going = []; // false ones that lost enough life: noted at the hit, taken away at the end of the tick
    private static readonly int[] LeftMarks = [600, 300, 60]; // the seconds left of a phase that are said
    private int _mark; // the next of them
    private int _copyMark; // the same for the clock of the copy, whose last minute has its own line
    private bool _falseFell, _lost;
    private readonly Dictionary<uint, uint> _rises = file.RisesByVnum();
    private MonsterEntity? _rising; // falling now with another already standing by `rises`: the pair counts once, at the second death

    public ILogger? Log { get; init; }

    public int MostAtOnce { get; init; } = DungeonFile.MaxMonstersAtOnce;

    /// <summary>A line of <c>spawn</c> that comes back: its living, and since when and for how long it waits (0: it waits for nothing)</summary>
    private struct Line
    {
        public int Alive;
        public ServerTimestamp Since;
        public int Wait;
        public int Held; // times in a row it waited because somebody stood on its point
    }

    /// <summary>How near its point (units of the game, each way) somebody must stand for a line not to come back yet, and how many times it waits for him</summary>
    private const int ComeBackClearance = 500, ComeBackWaits = 3;

    private Line[] _lines = []; // by the index of the spawn line; empty when no line of the phase comes back
    private ServerTimestamp _now = start, _lastLinesLook = start;

    /// <summary>The share of a phase's monster life, in percent, that one character must have dealt, taken or healed to have taken part in the phase (<c>Game:Dungeons:PhaseWorkPercent</c>)</summary>
    public int WorkPercent { get; init; } = 1;

    /// <summary>The acts a character must have in a phase besides the share of life: a blow that did damage, a blow taken, a healing that gave life back. One blow of a strong character is more than the share of a small phase (<c>Game:Dungeons:PhaseActs</c>). Two casts on members are enough alone</summary>
    public int PhaseActs { get; init; } = 5;

    /// <summary>The address the leader came from, for the limit of copies of one address (null: staff, or none known). Only in memory</summary>
    public string? Address { get; init; }
    private ServerTimestamp? _lastWave = start; // null: at once
    private int _kills;
    private int _target;
    private (int X, int Y) _floor = DungeonManager.Corner(copy, file.Entry.X, file.Entry.Y);

    /// <summary>The floor the copy is on, from 1: the dungeon notice tells it</summary>
    public int Floor { get; private set; } = 1;

    public Guid Account { get; } = account;
    public Map Copy { get; } = copy;
    public DungeonFile File { get; } = file;
    public ServerTimestamp Start { get; } = start;
    public bool Warned { get; set; }
    public Stage Now { get; private set; } = Stage.Gathering;

    /// <summary>Why the copy could not go on (a phase that found no ground for any monster): it closes, and nobody loses a day or a death. Null: nothing wrong</summary>
    public string? Broken { get; private set; }

    /// <summary>How long before the close for want of acts the copy says so</summary>
    internal static readonly TimeSpan NoActWarning = TimeSpan.FromSeconds(120);

    /// <summary>The phase that is on, or the last one that was; -1 before the first</summary>
    public int Phase { get; private set; } = -1;

    /// <summary>Who went up and whose wait is counted from leaving (<c>entry.waitMinutes</c>)</summary>
    public HashSet<uint> Went { get; } = [];

    public Action<DungeonRun, uint>? OnLeft { get; set; }

    public void PlaceEnded(uint character)
    {
        if (Went.Remove(character)) OnLeft?.Invoke(this, character);
    }

    /// <summary>Told once, when the last phase ends</summary>
    public Action<DungeonRun>? OnWon { get; set; }

    /// <summary>The places on this copy now (a list: the win asks it once)</summary>
    internal List<Place> Places() => world.PlacesOn(Copy);

    internal PlayerEntity? PlayerOf(uint character) => world.GetPlayerByPid(character) as PlayerEntity;

    internal MonsterEntity? TrueOne => _true?.Monster;

    /// <summary>The draw of the true one, among what was really put</summary>
#pragma warning disable CA5394 // a game draw, not a secret key
    internal static T Among<T>(Random dice, IReadOnlyList<T> put) => put[dice.Next(put.Count)];
#pragma warning restore CA5394

    public int Alive => _alive.Count;

    internal IEnumerable<MonsterEntity> AliveMonsters => _alive;

    public int Kills => _kills;

    public int PhasesOver { get; private set; }

    public int DeathsOf(uint character) => _deaths.GetValueOrDefault(character);

    public int ExperiencePercentOf(MonsterEntity monster) => monster.HelpPercent ?? File.ExperiencePercent; // a mark on the monster: Die takes it out of the run's sets before the experience is given

    public bool NoDrops(MonsterEntity monster) => _noDrops.Contains(monster.Proto.Id) || monster.NoLoot;

    public void MonsterDied(MonsterEntity monster)
    {
        if (!_alive.Remove(monster)) return;
        var rose = ReferenceEquals(_rising, monster);
        if (rose) _rising = null;
        CountForKeys(monster); // no key names one that gets up: the start refuses it
        if (monster.Line > 0 && --_lines[monster.Line - 1].Alive == 0)
            (_lines[monster.Line - 1].Since, _lines[monster.Line - 1].Wait) = (_now, File.PhaseList[Phase].Spawn![monster.Line - 1].BackAfterSeconds!.Value);
        if (_first.Remove(monster) && _true is { } real && real.Monster != monster) _falseFell = true; // only noted: Step says it
        Untrack(monster);
        if (!_summoned.Remove(monster) && !monster.NoKill && !rose) _kills++; // a call is no kill: a phase that ends by a number of kills cannot be ended by killing what the boss or the stone calls
    }

    /// <summary>
    /// A death is counted and the place decides how the dead restart (<see cref="Place.Restart"/>, read right after by <c>Die</c>): the
    /// server's waits, on the start of the floor (with <c>riseOnTheSpot</c>, where he fell), and "here" refused when no death is left
    /// </summary>
    public void PlayerDied(PlayerEntity player)
    {
        _deaths[player.Player.Id] = DeathsOf(player.Player.Id) + 1;
        var outOfDeaths = OutOfDeaths(player.Player.Id);
        if (world.PlaceOf(player.Player.Id) is { } place) place.Restart = player.StandardRestart with { HereAllowed = !outOfDeaths, Here = File.RiseOnTheSpot ? null : DungeonManager.Spread(Copy, _floor, place.Slot) };
        if (outOfDeaths) player.SendText(Texts.Dungeons.OutOfDeaths);
        else if (File.Deaths > 0) player.SendText(Texts.Dungeons.DeathsLeft, File.Deaths - DeathsOf(player.Player.Id));
    }

    internal bool OutOfDeaths(uint character) => File.Deaths > 0 && DeathsOf(character) >= File.Deaths;

    public uint RisesInto(MonsterEntity monster) => _rises.GetValueOrDefault(monster.Proto.Id, monster.Proto.ResurrectionId);

    public void Reborn(MonsterEntity dead, MonsterEntity next)
    {
        if (!_alive.Contains(dead)) return;
        if (dead.GrownPercent > 0) next.GrowLife(dead.GrownPercent);
        (next.NoLoot, next.HelpPercent, next.Called) = (dead.NoLoot, dead.HelpPercent, dead.Called); // of a wave or of a call, as the dead one was
        // experienceFor limits what is paid: a helper of a wave that gets up again has been paid for
        if (dead.Called && !_summoned.Contains(dead) && File.PhaseList[Phase].Waves?.ExperienceFor is not null) next.HelpPercent = 0;
        if (_rises.ContainsKey(dead.Proto.Id)) _rising = dead;
        Track(next);
        if (_wave.Contains(dead)) _wave.Add(next); // a helper that got up again is still one
        // next takes the place of dead in all the phase waits for: the first of the phase, the true one, a spawn line that comes back
        if (_first.Contains(dead)) _first.Add(next);
        if (_true is { } real && real.Monster == dead)
        {
            _true = (next, real.Place);
            _first.Remove(dead); // or its death would read as a false one falling
        }

        if (dead.Line > 0)
        {
            next.Line = dead.Line;
            _lines[dead.Line - 1].Alive++;
        }

        if (_summoned.Contains(dead)) _summoned.Add(next);
    }

    public void Gone(MonsterEntity monster)
    {
        if (!_alive.Remove(monster)) return;
        _first.Remove(monster);
        _summoned.Remove(monster);
        Untrack(monster);
        if (monster.Line > 0 && --_lines[monster.Line - 1].Alive == 0) // its spawn line comes back as after a death
            (_lines[monster.Line - 1].Since, _lines[monster.Line - 1].Wait) = (_now, File.PhaseList[Phase].Spawn![monster.Line - 1].BackAfterSeconds!.Value);
    }

    public bool MayCall(int count) => _alive.Count + count <= MostAtOnce;

    public void Called(MonsterEntity monster)
    {
        Track(monster);
        _summoned.Add(monster);
        (monster.NoLoot, monster.HelpPercent) = (true, _helpPercent);
        if (monster.Line == 0) return;
        _lines[monster.Line - 1].Alive++; // one revived takes back the place of the dead one on its spawn line: nothing comes back while it stands
        (_lines[monster.Line - 1].Wait, _lines[monster.Line - 1].Held) = (0, 0);
    }

    public bool MayComeBack(PlayerEntity player) => !OutOfDeaths(player.Player.Id);

    /// <summary>
    /// Once a tick, after the maps. Returns true when the clock ended the copy. The phases go first: a win and the end of time in the
    /// same tick is a win.
    /// </summary>
    public bool Step(TickContext ctx)
    {
        _now = ctx.Timestamp;
        if (Broken is not null) return End();
        Call();
        LetFalseOnesGo();
        StepPhases(ctx);
        StepDoors();
        GiveLifeBack(ctx);
        GiveLinesLifeBack(ctx);
        MoveBosses(ctx);
        WatchPresence(ctx);
        if (Broken is not null || _lost) return End();
        if (Now == Stage.Won) return ctx.ElapsedSince(_since) >= wonTime && End();
        var left = TimeSpan.FromSeconds(File.TimeLimitSeconds) - ctx.ElapsedSince(Start);
        if (left <= TimeSpan.Zero)
        {
            if (File.PhaseList.Count > 0) Announce(File.SayLost); // a dungeon of phases that the clock ends was lost: one of an open room only ends
            return End();
        }

        // 10 and 5 minutes; those that fit the copy's clock
        while (_copyMark < LeftMarks.Length - 1 && LeftMarks[_copyMark] >= File.TimeLimitSeconds) _copyMark++;
        if (_copyMark < LeftMarks.Length - 1 && left <= TimeSpan.FromSeconds(LeftMarks[_copyMark])) Tell(Texts.Dungeons.CopyLeft, LeftMarks[_copyMark++] / 60);

        // the world sends everybody to the exit, then empties it
        if (!Warned && left <= TimeSpan.FromSeconds(Math.Min(DungeonFile.WarnSeconds, File.TimeLimitSeconds / 2)))
        {
            Warned = true;
            Tell(Texts.Dungeons.ClosesIn, (int)Math.Ceiling(left.TotalSeconds));
        }

        return noAct is { } limit && Now == Stage.Fighting && NoAct(ctx, limit);
    }

    private enum Presence { Inside, Taken, Offline }

    private readonly Dictionary<uint, (Presence State, string Name)> _present = new();
    private readonly List<uint> _members = []; // the keys of _present, to walk it by index
    private ServerTimestamp _lastLook;

    /// <summary>
    /// Once a second: the others are told when a member leaves the dungeon (his place is gone, he cannot come back), is taken somewhere else, or
    /// loses the connection, and when he is back. A member is followed from the first time he is inside
    /// </summary>
    private void WatchPresence(TickContext ctx)
    {
        if (Now == Stage.Won || Copy.Closing || ctx.ElapsedSince(_lastLook) < TimeSpan.FromSeconds(1)) return; // the way out at the end is no leaving
        _lastLook = ctx.Timestamp;
        // the places of the world are walked only while somebody of the copy has not been seen inside yet: after that, the members seen
        if (_members.Count < Copy.PlaceCount)
        {
            foreach (var place in world.AllPlaces)
            {
                if (place.Map != Copy || _present.ContainsKey(place.CharacterId)) continue;
                if (PlayerOf(place.CharacterId) is { LeftTheGame: false } seen && seen.SpawnedOn == Copy && seen.WarpTo is null)
                {
                    _present[place.CharacterId] = (Presence.Inside, seen.Name);
                    _members.Add(place.CharacterId);
                }
            }
        }

        for (var i = _members.Count - 1; i >= 0; i--)
        {
            var character = _members[i];
            var (before, name) = _present[character];
            if (world.PlaceOf(character)?.Map != Copy)
            {
                // the place is gone: he left, and cannot come back
                _present.Remove(character);
                _members.RemoveAt(i);
                TellOthers(character, Texts.Dungeons.MemberLeft, name);
                continue;
            }

            var player = PlayerOf(character);
            var now = player is null or { LeftTheGame: true } ? Presence.Offline
                : player.SpawnedOn == Copy && player.WarpTo is null ? Presence.Inside : Presence.Taken;
            if (now == before) continue;
            _present[character] = (now, player?.Name ?? name);
            TellOthers(character, now switch
            {
                Presence.Inside => Texts.Dungeons.MemberBack,
                Presence.Taken => Texts.Dungeons.MemberTaken,
                _ => Texts.Dungeons.MemberLost,
            }, player?.Name ?? name);
        }
    }

    private void TellOthers(uint except, Text text, string name)
    {
        foreach (var entity in Copy.Entities)
        {
            if (entity is PlayerEntity p && p.Player.Id != except) p.SendText(text, name);
        }
    }

    /// <summary>A phase is under way and nobody acts: told 2 minutes before, and the copy closes at the limit. Any act starts the count again</summary>
    private bool NoAct(TickContext ctx, TimeSpan limit)
    {
        var step = ctx.ElapsedSince(_noActLook);
        _noActLook = ctx.Timestamp;
        if (_acted)
        {
            (_acted, _noActWarned, _quiet) = (false, false, TimeSpan.Zero);
            return false;
        }

        if (Copy.PlayerCount == 0) return false; // the time stands still: the places hold the copy, each for its time
        _quiet += step;
        if (_quiet >= limit)
        {
            Tell(Texts.Dungeons.IdleClosed);
            return End();
        }

        if (!_noActWarned && limit - _quiet <= NoActWarning)
        {
            _noActWarned = true;
            Tell(Texts.Dungeons.IdleCloses, (int)Math.Ceiling((limit - _quiet).TotalSeconds));
        }

        return false;
    }

    public void Acted() => _acted = true;

    /// <summary>The file's word on the loss of experience at a death (null: the normal rule)</summary>
    public int? DeathLossPercent => File.DeathLossPercent;

    public int? AbsentSeconds => File.AbsentSeconds;

    /// <summary>A phase ends: each character that has entered the copy had it run, also while he is away (a place is a right to be in it), and acted in it or not (the prize asks for half of them)</summary>
    private void ClosePhase()
    {
        PhasesOver++;
        var need = Math.Max(1, _life * WorkPercent / 100); // what a phase asks of one character: a small share of the life of its monsters
        foreach (var place in world.PlacesOn(Copy))
        {
            if (place.Entered)
            {
                place.PhasesRan++;
                // a cast is half of the share, counted in halves so that nothing rounds; the share needs its acts too, and two casts on members are enough alone
                if (place.Casts >= 2 || (2 * place.Work + place.Casts * need >= 2 * need && place.Acts >= PhaseActs)) place.PhasesActed++;
            }

            (place.Work, place.Casts, place.Acts) = (0, 0, 0);
        }
    }

    private bool End()
    {
        EndKeys();
        EndSmith();
        LogDoors();
        Copy.Closing = true;
        return true;
    }

    private void StepPhases(TickContext ctx)
    {
        var phases = File.PhaseList;
        if (phases.Count == 0 || Now == Stage.Won) return;
        switch (Now)
        {
            case Stage.Gathering:
                // everybody who has a place is in, or the time to wait is over
                if ((Copy.PlaceCount > 0 && Copy.PlayerCount >= Copy.PlaceCount) || ctx.ElapsedSince(Start) >= GatherTime) Begin(0, ctx);
                break;
            case Stage.Resting:
                if (phases[Phase].GoOn is { } goOn) StepRest(goOn, ctx);
                else if (ctx.ElapsedSince(_since) >= TimeSpan.FromSeconds(phases[Phase].RestSeconds)) Begin(Phase + 1, ctx);
                break;
            case Stage.Fighting:
                var phase = phases[Phase];
                if (Finished(phase.Until))
                {
                    Finish(ctx);
                    break;
                }

                if (phase.LimitSeconds is { } limit)
                {
                    var left = TimeSpan.FromSeconds(limit) - ctx.ElapsedSince(_since);
                    if (left <= TimeSpan.Zero)
                    {
                        Lose();
                        break;
                    }

                    if (_mark < LeftMarks.Length && left <= TimeSpan.FromSeconds(LeftMarks[_mark]))
                    {
                        Tell(Texts.Dungeons.PhaseLeft, LeftMarks[_mark] / 60);
                        _mark++;
                    }
                }

                if (_falseFell)
                {
                    _falseFell = false;
                    Announce(phase.TrueOne!.SayFalse);
                }

                if (_lines.Length > 0 && ctx.ElapsedSince(_lastLinesLook) >= TimeSpan.FromSeconds(1)) ComeBack(phase, ctx);

                if (phase.Waves is { } waves && (waves.Around == 0 || (_helped is not null && _alive.Contains(_helped))) &&
                    ctx.ElapsedSince(_lastWave) >= TimeSpan.FromSeconds(waves.EverySeconds))
                {
                    // with the field full the wave waits; a boss's helpers count only each other, inside the limit of the copy
                    if (waves.Around == 0 ? _alive.Count + _waveSize <= waves.MaxAlive : _wave.Count + _waveSize <= waves.MaxAlive && MayCall(_waveSize))
                    {
                        _lastWave = ctx.Timestamp;
                        Put(_helped is null ? waves.Spawn! : NextTo(_helped, waves.Spawn!), first: false);
                    }
                }

                break;
        }
    }

    /// <summary>The monsters a spawn puts: its count, times the leader and the members when it is a group</summary>
    internal static int SizeOf(World.World world, PhaseSpawn s) =>
        s.Count * (s.Group == 0 ? 1 : 1 + (world.GetGroup(s.Group) is { } group ? group.Members.Length : 0));

    private bool Finished(PhaseEnd until) => until.Kind switch
    {
        PhaseEnd.EndKind.All => _first.Count == 0,
        PhaseEnd.EndKind.Vnum => !_byVnum.ContainsKey(until.Vnum),
        PhaseEnd.EndKind.Vnums => NoneAlive(until),
        PhaseEnd.EndKind.Kills => _kills >= _target,
        PhaseEnd.EndKind.True => _true is { } real && !_alive.Contains(real.Monster),
        PhaseEnd.EndKind.Used => _used,
        _ => false,
    };

    private bool NoneAlive(PhaseEnd until)
    {
        foreach (var vnum in until.Killed!.Value.EnumerateArray())
        {
            if (_byVnum.ContainsKey(vnum.GetUInt32())) return false;
        }

        return true;
    }

    private void Finish(TickContext ctx)
    {
        ClosePhase();
        _since = ctx.Timestamp;
        LogTrueOne();
        EndKeys();
        TakeAway(); // what the waves left does not walk into the next phase
        if (Phase + 1 >= File.PhaseList.Count)
        {
            Now = Stage.Won;
            Tell(Texts.Dungeons.Won, (int)wonTime.TotalSeconds);
            Announce(File.SayWon);
            OnWon?.Invoke(this);
        }
        else
        {
            Now = Stage.Resting;
        }
    }

    /// <summary>The clock of the phase ran out before its end: one line, and the run is lost (the copy closes and everybody goes out)</summary>
    private void Lose()
    {
        _lost = true;
        EndKeys();
        LogTrueOne();
        if (File.SayLost is { } line) Announce(line);
        else Tell(Texts.Dungeons.PhaseLost);
    }

    private void TakeAway()
    {
        foreach (var left in _alive.ToList()) world.DespawnEntity(left);
        _alive.Clear();
        _first.Clear();
        _byVnum.Clear();
    }

    /// <summary>The false ones that lost enough life go: no kill, no loot, no experience. One that a later blow of the tick killed is gone already</summary>
    private void LetFalseOnesGo()
    {
        foreach (var monster in _going)
        {
            if (!_alive.Remove(monster)) continue;
            _first.Remove(monster);
            Untrack(monster);
            world.DespawnEntity(monster);
            _falseFell = true;
        }

        _going.Clear();
    }

    /// <summary>Only when the phase has ended: until then nothing says which one it was, not to the players and not to the staff</summary>
    private void LogTrueOne()
    {
        if (_true is not { } real) return;
        var at = File.PhaseList[Phase].TrueOne!.Places![real.Place];
        Log?.LogInformation("Dungeon {Id}: copy {Number}, phase {Phase}: the true one was at place {Place} ({X}, {Y})", File.Id, Copy.Number, Phase + 1, real.Place + 1, at.X, at.Y);
    }

    /// <summary>
    /// Once a second: a line whose time is over is put again where it was. It waits 5 seconds more when it does not fit in the limit at once, when
    /// there is no free ground, and, up to <see cref="ComeBackWaits"/> times, when somebody stands there
    /// </summary>
    private void ComeBack(DungeonPhase phase, TickContext ctx)
    {
        _lastLinesLook = ctx.Timestamp;
        for (var n = 0; n < _lines.Length; n++)
        {
            if (_lines[n].Wait == 0 || ctx.ElapsedSince(_lines[n].Since) < TimeSpan.FromSeconds(_lines[n].Wait)) continue;
            var line = phase.Spawn![n];
            if (_alive.Count + SizeOf(world, line) <= MostAtOnce) // what a boss called takes room too
            {
                if (_lines[n].Held < ComeBackWaits && SomebodyNear(line)) _lines[n].Held++;
                else PutLine(line, n, first: false, ofSpawn: true);
            }

            if (_lines[n].Alive > 0) (_lines[n].Wait, _lines[n].Held) = (0, 0);
            else (_lines[n].Since, _lines[n].Wait) = (ctx.Timestamp, 5);
        }
    }

    private bool SomebodyNear(PhaseSpawn line)
    {
        var (x, y) = DungeonManager.Corner(Copy, line.X, line.Y);
        foreach (var entity in Copy.Entities)
        {
            if (entity is PlayerEntity { Dead: false, Invisible: false } p && Math.Abs(p.PositionX - x) <= ComeBackClearance && Math.Abs(p.PositionY - y) <= ComeBackClearance) return true;
        }

        return false;
    }

    private int _party = 1; // the members in the copy when this floor began (at least 1)

    /// <summary>The party is counted by its places: who has the right to be in the copy counts, offline, on the way or dead; who left for good has none</summary>
    private int PartyByPlaces() => Math.Max(1, Copy.PlaceCount);

    private void Begin(int index, TickContext ctx)
    {
        var phase = File.PhaseList[index];
        var floor = DungeonManager.Corner(Copy, phase.At.X, phase.At.Y);
        Phase = index;
        Now = Stage.Fighting;
        _lastWave = _since = _lastLifeBack = ctx.Timestamp;
        BeginLifeBack(phase, ctx.Timestamp);
        _kills = 0;
        _life = 0;
        _called.Clear();
        _calls.Clear();
        _summoned.Clear();
        _first.Clear();
        _alive.Clear();
        _bosses.Clear();
        _byVnum.Clear();
        _places.Clear();
        _gates.Clear();
        (_helped, _waveBorn) = (null, 0);
        _wave.Clear();
        _true = null;
        _going.Clear();
        _falseFell = false;
        _mark = 0;
        _waveSize = phase.Waves?.Spawn?.Sum(s => SizeOf(world, s)) ?? 0;
        _helpPercent = phase.Waves?.ExperiencePercent ?? PhaseWaves.DefaultExperiencePercent;
#pragma warning disable CA5394 // the number of kills of a phase is a game draw, not a secret
        _target = phase.GoOn is null && phase.Until.Kind == PhaseEnd.EndKind.Kills ? dice.Next(phase.Until.Kills![0], phase.Until.Kills[1] + 1) : 0;
#pragma warning restore CA5394
        var newFloor = floor != _floor;
        if (newFloor) GoTo(floor, DungeonManager.LookOf(Copy, phase, floor), announce: index > 0); // the same floor: nobody is moved, nobody stands up
        if (index == 0 || newFloor) _party = PartyByPlaces(); // the places when the floor begins: it does not change when somebody leaves
        (_noActLook, _quiet, _acted, _noActWarned) = (ctx.Timestamp, TimeSpan.Zero, false, false);
        Announce(phase.Say);
        BeginDoors(phase);
        if (phase.GoOn is { } rest)
        {
            _lines = [];
            Put(phase.AtStart(), first: true);
            BeginRest(rest, phase);
            return;
        }

        if (phase.LimitSeconds is { } limit)
        {
            Tell(Texts.Dungeons.PhaseClock, (limit + 59) / 60);
            while (_mark < LeftMarks.Length && LeftMarks[_mark] >= limit) _mark++; // only those that fit
        }

        BeginKeys(phase);
        var start = phase.AtStart();
        _lines = start.Any(s => s.BackAfterSeconds is not null) ? new Line[start.Count] : [];
        Put(start, first: true);
        for (var n = 0; n < _lines.Length; n++)
        {
            if (start[n].BackAfterSeconds is not null && _lines[n].Alive == 0) (_lines[n].Since, _lines[n].Wait) = (ctx.Timestamp, 5); // no free ground yet
        }

        if (_places.Count > 0) DrawTrueOne(phase.TrueOne!); // after they are all put: the order of the making says nothing
        if (start.Count > 0 && _alive.Count == 0)
        {
            // not one monster found free ground: a phase that ends at once with nothing killed would be a win that nobody played
            Broken = $"phase {index} put no monster: no free ground near its points";
            Tell(Texts.Dungeons.Broken);
        }
    }

    private void DrawTrueOne(PhaseTrueOne floor)
    {
        _true = Among(dice, _places);
        if (floor.FalseGoesAtPercent is null) return;
        foreach (var (monster, _) in _places)
        {
            if (monster == _true.Value.Monster) continue;
            (monster.NoLoot, monster.NoKill, monster.HelpPercent, monster.Watch) = (true, true, 0, this); // marks of the server alone: killed by one blow, it is as one that goes
        }
    }

    /// <summary>The boss is hurt and lives: every threshold it is below and has not called yet calls its help, once</summary>
    public void Hurt(MonsterEntity boss)
    {
        if (Phase < 0) return;
        if (File.PhaseList[Phase].TrueOne is { FalseGoesAtPercent: { } goes })
        {
            if (boss.Health * 100L <= boss.MaxHealth * (100L - goes)) // only a false one is watched here
            {
                _going.Add(boss);
                boss.Watch = null; // once is enough
            }

            return;
        }

        if (_helped is null && File.PhaseList[Phase].Waves is { Around: var around } && around == boss.Proto.Id)
            (_helped, _lastWave) = (boss, null); // the first blow: his helpers come at the end of this tick

        if (File.PhaseList[Phase].Thresholds is not { } thresholds) return;
        var life = boss.HealthPercentage;
        for (var i = 0; i < thresholds.Count; i++)
        {
            var t = thresholds[i];
            if (life < t.BelowPercent && _called.Add((boss, i))) _calls.Add((boss, t)); // only noted: the help comes at the end of the tick
        }
    }

    private MonsterEntity? _helped; // the boss of waves.around, once he is hurt
    private int _waveBorn; // the monsters the waves of this phase have put: experienceFor counts them
    private readonly HashSet<MonsterEntity> _wave = []; // those of them that live

    private List<PhaseSpawn> NextTo(MonsterEntity boss, IReadOnlyList<PhaseSpawn> list)
    {
        var x = (boss.PositionX - (int)Copy.Position.X) / 100;
        var y = (boss.PositionY - (int)Copy.Position.Y) / 100;
        return list.Select(s => s with { X = x, Y = y }).ToList();
    }

    private void Call()
    {
        foreach (var (boss, t) in _calls)
        {
            Announce(t.Say);
            var x = (boss.PositionX - (int)Copy.Position.X) / 100;
            var y = (boss.PositionY - (int)Copy.Position.Y) / 100;
            var put = t.Group != 0
                ? Enumerable.Range(0, t.Count).SelectMany(_ => Copy.SpawnGroupMonsters(t.Group, x, y)).ToList()
                : Enumerable.Range(0, t.Count).Select(_ => Copy.SpawnMonster(t.Monster, x, y)).OfType<MonsterEntity>().ToList();
            foreach (var monster in put)
            {
                Track(monster);
                _summoned.Add(monster);
                (monster.NoLoot, monster.HelpPercent, monster.Called) = (true, _helpPercent, true); // the help of the boss carries nothing: a boss that is hurt again and again is no farm
            }
        }

        _calls.Clear();
    }

    /// <summary>The spawns of the start of a phase (<paramref name="first"/>), or of a wave</summary>
    private void Put(IReadOnlyList<PhaseSpawn> list, bool first)
    {
        for (var n = 0; n < list.Count; n++) PutLine(list[n], n, first, ofSpawn: first);
    }

    /// <param name="ofSpawn">A line of spawn (or a place of the true one), at the start or coming back: ordinary monsters. Else a wave</param>
    private void PutLine(PhaseSpawn s, int n, bool first, bool ofSpawn)
    {
#pragma warning disable CA5394 // a game draw, not a secret
        if (s.Places is { } spots && spots[dice.Next(spots.Count)] is var spot) s = s with { X = spot.X, Y = spot.Y };
#pragma warning restore CA5394
        // the lines of spawn beside a true one are no stones: not watched as the first of the phase, not drawn from
        var stones = Phase >= 0 ? File.PhaseList[Phase].TrueOne?.Places?.Count : null;
        for (var i = 0; i < s.Count; i++)
        {
            // no free ground: one less
#pragma warning disable CA5394 // a game draw (P20), not a secret
            var kind = s.OneOf is { } drawn ? drawn[dice.Next(drawn.Count)] : s.Monster;
#pragma warning restore CA5394
            var put = s.Group != 0 ? Copy.SpawnGroupMonsters(s.Group, s.X, s.Y) : Copy.SpawnMonster(kind, s.X, s.Y) is { } one ? [one] : [];
            foreach (var monster in put)
            {
                if (s.LifePerMemberPercent > 0) monster.GrowLife(100 + (long)s.LifePerMemberPercent * (_party - 1));
                Track(monster);
                PutGate(monster, s);
                if (first && (stones is null || n < stones))
                {
                    _first.Add(monster);
                    if (stones is not null) _places.Add((monster, n));
                }

                if (!ofSpawn && Phase >= 0)
                {
                    var waves = File.PhaseList[Phase].Waves;
                    (monster.NoLoot, monster.HelpPercent) = (waves is { Drops: false }, waves?.ExperienceFor is { } most && ++_waveBorn > most ? 0 : _helpPercent);
                    monster.Called = true; // a wave comes by the clock, with drops or not: a quest does not count it
                    _wave.Add(monster);
                }
                else if (ofSpawn && s.BackAfterSeconds is not null)
                {
                    monster.Line = n + 1;
                    _lines[n].Alive++;
                }

                if (Phase >= 0 && File.PhaseList[Phase] is { } phase && phase.Until?.Vnum == monster.Proto.Id &&
                    (phase.Thresholds is { Count: > 0 } || phase.Waves?.Around == monster.Proto.Id)) monster.Watch = this;
            }
        }
    }

    private void Track(MonsterEntity monster)
    {
        if (!_alive.Add(monster)) return;
        if (Held is { } held && held.Until.Vnum == monster.Proto.Id)
        {
            monster.AidedBy = this; // whatever put it: a line, a call, one standing up again
            if (held.Boss is { } boss)
            {
                monster.Moves = new BossClock(boss);
                _bosses.Add(monster);
            }
        }

        _life += monster.MaxHealth; // the real life: grown for the party, if it was
        _byVnum[monster.Proto.Id] = _byVnum.GetValueOrDefault(monster.Proto.Id) + 1;
    }

    private void Untrack(MonsterEntity monster)
    {
        _wave.Remove(monster);
        if (monster.Moves is not null) _bosses.Remove(monster);
        if (!_byVnum.TryGetValue(monster.Proto.Id, out var n)) return;
        if (n <= 1) _byVnum.Remove(monster.Proto.Id);
        else _byVnum[monster.Proto.Id] = n - 1;
    }

    /// <summary>The start of a floor: the places remember it, and who is in the copy is put there; the dead stand up unless they are out of deaths</summary>
    private void GoTo((int X, int Y) floor, (int X, int Y)? look, bool announce)
    {
        _floor = floor;
        Floor++;
        foreach (var place in world.PlacesOn(Copy))
        {
            place.Entry = floor;
            place.Look = look;
            if (world.GetPlayerByPid(place.CharacterId) is not PlayerEntity { LeftTheGame: false, WarpTo: null } player || player.SpawnedOn != Copy) continue; // one with a warp pending is leaving
            var at = DungeonManager.Spread(Copy, floor, place.Slot);
            player.PutOnFloor(at.X, at.Y, look);
            player.TellDungeon();
            if (player.Dead && !OutOfDeaths(place.CharacterId))
            {
                player.Revive(false); // the server's own: no wait, no rule
            }

            if (announce) player.SendText(Texts.Dungeons.NextFloor);
        }
    }

    /// <summary>A line of the file, to everybody in the copy as an announcement, each in his language</summary>
    private void Announce(TextPair? line)
    {
        if (line is null) return;
        foreach (var entity in Copy.Entities)
        {
            if (entity is PlayerEntity player) player.SendChatNotice(line.For(player.Language));
        }
    }

    private void Tell(Text text, params object[] args)
    {
        foreach (var entity in Copy.Entities)
        {
            if (entity is PlayerEntity player) player.SendText(text, args);
        }
    }
}
