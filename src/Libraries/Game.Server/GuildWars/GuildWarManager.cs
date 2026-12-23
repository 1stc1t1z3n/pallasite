using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Pallasite.API;
using Pallasite.API.Game.Guild;
using Pallasite.API.Game.World;
using Pallasite.API.Packets.Guild;
using Pallasite.Game.Extensions;
using Pallasite.Game.Persistence.Entities.Guilds;
using Pallasite.Game.World;

namespace Pallasite.Game.GuildWars;

/// <summary>What the hit rule and the death rule ask of the guild wars (the wars are decided by <see cref="GuildWarManager"/>)</summary>
public interface IGuildWarRules
{
    /// <summary>The two players belong to guilds that fight a running war with each other</summary>
    bool AreEnemies(IPlayerEntity a, IPlayerEntity b);

    /// <summary>The player's guild fights a running war with any guild</summary>
    bool InWar(IPlayerEntity player);

    /// <summary>
    /// A player killed another one: if their guilds fight a running war, the killer's guild scores the victim's level.
    /// <c>true</c> when it was a war kill (which costs no alignment).
    /// </summary>
    bool Killed(IPlayerEntity killer, IPlayerEntity victim);

    /// <summary>How a player killed in a war restarts, from the rule it had (<c>Game:Guild:WarRestart*</c>)</summary>
    RestartRule Restart(RestartRule rule);
}

/// <summary>
/// The guild wars (S2-32, docs/design/guild-wars.md): declaring, answering, starting, scoring and ending the field war
/// between two guilds. The state is in memory and is changed on the tick only; every change is first written by an
/// awaited call of <see cref="GuildWarStore"/> (off the tick, the continuation comes back to it), so a restart loses
/// at most the scores of the last ten seconds. The hit rule reads a copy of the running pairs (<see cref="_running"/>),
/// which is replaced as a whole, so it never locks and never allocates.
/// <para>
/// With more than one core process on one database, each process keeps the wars in memory and tells its own players.
/// What one process does (declare, accept, refuse, start, a point, the end, a guild gone) goes to the others in the
/// shared cache (<see cref="Message"/>), and each applies it the same way the doer did: every step is idempotent, so a
/// process that did the same thing by its clock (the run out of a declaration, the start, the end) and then hears of it
/// does not tell its players twice. The database decides who does a start or an end (one update wins); a process
/// that lost reads the state and applies it. A lost message costs a process one notice to its players and, for a
/// point, a few points on its screens: the database keeps the scores written by the clock.
/// </para>
/// </summary>
internal sealed partial class GuildWarManager(ILogger<GuildWarManager> logger, ICacheManager cache, IServiceScopeFactory scopes,
    IOptions<GameOptions> options, IWorld world, SimulationThread? simulation = null, TimeProvider? time = null)
    : IGuildWarRules, ILoadable, IDisposable
{
    private const string Channel = "guild:war";

    public enum MessageKind
    {
        Declared, Accepted, Refused, Expired, Cancelled, Started, Point, Ended, Gone
    }

    /// <summary>What goes between cores. A class with properties: the shared cache turns it into text and back.</summary>
    public sealed class Message
    {
        public Guid OwnerCore { get; set; }
        public MessageKind Kind { get; set; }
        public uint WarId { get; set; }
        public uint A { get; set; }
        public uint B { get; set; }
        public string NameA { get; set; } = "";
        public string NameB { get; set; } = "";
        public uint OwnerA { get; set; }
        public uint OwnerB { get; set; }
        public uint DeclaredBy { get; set; }
        public byte Type { get; set; }
        public DateTime ExpiresAt { get; set; }
        public DateTime StartsAt { get; set; }
        public DateTime EndsAt { get; set; }

        /// <summary>The guild that refused, scored or is gone</summary>
        public uint Guild { get; set; }
        public int Points { get; set; }

        /// <summary>1 when the point was the guild's first kill of that victim in the war</summary>
        public int NewKill { get; set; }
        public int ScoreA { get; set; }
        public int ScoreB { get; set; }
        public uint Winner { get; set; }
        public int WinnerPoints { get; set; }
        public int LoserPoints { get; set; }
        public string Name { get; set; } = "";
    }

    private sealed class War(StoredWar stored)
    {
        public uint Id { get; } = stored.Id;
        public uint A { get; } = stored.GuildA;
        public uint B { get; } = stored.GuildB;
        public string NameA { get; } = stored.NameA;
        public string NameB { get; } = stored.NameB;
        public uint OwnerA { get; } = stored.OwnerA;
        public uint OwnerB { get; } = stored.OwnerB;
        public uint DeclaredBy { get; } = stored.DeclaredBy;
        public byte Type { get; } = stored.Type;
        public GuildWarStatus Status { get; set; } = stored.Status;
        public DateTime ExpiresAt { get; } = stored.ExpiresAt;
        public DateTime StartsAt { get; set; } = stored.StartsAt ?? default;
        public DateTime EndsAt { get; set; } = stored.EndsAt ?? default;
        public int ScoreA { get; set; } = stored.ScoreA;
        public int ScoreB { get; set; } = stored.ScoreB;
        public int KillsA { get; set; } = stored.KillsA;
        public int KillsB { get; set; } = stored.KillsB;

        /// <summary>The time is up: out of the running pairs, no hit and no point, only the end write is left</summary>
        public bool Over { get; set; }

        /// <summary>Per (killer guild, victim): when the guild last scored on that player and how many times in a row within the window</summary>
        public Dictionary<(uint Guild, uint Victim), (DateTime At, int Times)> Recent { get; } = [];
        public bool Dirty { get; set; }
        public bool Busy { get; set; }
        public int EndMisses { get; set; }
        public DateTime LastFlush { get; set; }

        public bool Open => Status is GuildWarStatus.Waiting or GuildWarStatus.OnWar;
        public uint Target => DeclaredBy == A ? B : A;
        public bool Has(uint guild) => guild == A || guild == B;
        public uint Other(uint guild) => guild == A ? B : A;
        public string NameOf(uint guild) => guild == A ? NameA : NameB;
        public int ScoreOf(uint guild) => guild == A ? ScoreA : ScoreB;
    }

    private static readonly TimeSpan FlushEvery = TimeSpan.FromSeconds(10);
    private readonly GuildOptions _options = options.Value.Guild;
    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly GuildWarStore _store = new(scopes);
    private readonly CancellationTokenSource _stop = new();

    /// <summary>The wars of the database are in memory (false from the start until the first read works)</summary>
    private volatile bool _loaded = true;

    /// <summary>Seconds between two tries to read the wars again after the read at start failed</summary>
    internal const int LoadRetrySeconds = 5;

    /// <summary>Where the wars are read from (the store; a test replaces it)</summary>
    internal Func<CancellationToken, Task<StoredWar[]>>? ReadWars { get; set; }
    private readonly Guid _id = Guid.NewGuid();
    private readonly List<War> _wars = []; // the wars that are not ended (tick only)
    private readonly HashSet<uint> _busy = []; // guilds with a declare or an answer in flight (tick only)
    private readonly Dictionary<uint, DateTime> _paced = []; // player -> when the next /war or /nowar is allowed (tick only)
    private (uint A, uint B, long EndsAt)[] _running = []; // read by every hit; replaced, never changed

    private DateTime Now => _time.GetUtcNow().UtcDateTime;

    public async Task LoadAsync(CancellationToken token = default)
    {
        var subscriber = cache.Shared.Subscribe();
        subscriber.Register<Message>(Channel, message => OnTheTick(() => Apply(message)));
        subscriber.Listen();
        _loaded = false;
        try
        {
            await LoadWarsAsync(token);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            // the loop tries again every few seconds; until it works a war is not declared
            logger.LogError(e, "The guild wars could not be read at start; trying again every {Seconds} s", LoadRetrySeconds);
        }

        _ = TickLoopAsync(_stop.Token);
    }

    /// <summary>The wars that are not ended come back into memory; the clock then starts or ends the ones whose time passed</summary>
    internal async Task LoadWarsAsync(CancellationToken token = default)
    {
        var wars = await (ReadWars ?? _store.LoadAsync)(token);
        OnTheTick(() =>
        {
            // a war that a message already put in memory before this read is not added twice
            foreach (var stored in wars)
            {
                if (!_wars.Exists(w => w.Id == stored.Id)) _wars.Add(new War(stored));
            }

            PublishRunning();
            _loaded = true;
        });
    }

    /// <summary>A war is being written or sent right now (tests wait for it)</summary>
    /// <summary>How many wars are in memory (tests)</summary>
    internal int WarCount => _wars.Count;

    internal bool Working => _wars.Exists(w => w.Busy);

    public void Dispose()
    {
        _stop.Cancel();
        _stop.Dispose();
    }

    private void OnTheTick(Action work)
    {
        if (simulation is { } sim && !sim.IsCurrent) sim.Posted.Enqueue(work);
        else work();
    }

    private async Task TickLoopAsync(CancellationToken token)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1), _time);
        try
        {
            var sinceTry = 0;
            while (await timer.WaitForNextTickAsync(token))
            {
                OnTheTick(Advance);
                if (_loaded || ++sinceTry < LoadRetrySeconds) continue;
                sinceTry = 0;
                try
                {
                    await LoadWarsAsync(token);
                }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    if (logger.IsEnabled(LogLevel.Warning)) logger.LogWarning(e, "The guild wars could not be read yet");
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    // ---- the hit rule ---------------------------------------------------------------------------------------

    /// <summary>The guilds this one fights a running war with (the party finder hides the listings of a boss from them)</summary>
    internal IReadOnlyList<uint> EnemiesOf(uint guild)
    {
        var pairs = _running;
        if (pairs.Length == 0) return [];
        var now = Now.Ticks;
        List<uint>? enemies = null;
        foreach (var (x, y, ends) in pairs)
        {
            if (now < ends && (x == guild || y == guild)) (enemies ??= []).Add(x == guild ? y : x);
        }

        return enemies ?? [];
    }

    public bool AreEnemies(IPlayerEntity a, IPlayerEntity b)
    {
        var pairs = _running;
        if (pairs.Length == 0) return false;
        if (a.Player.GuildId is not { } ga || b.Player.GuildId is not { } gb || ga == gb) return false;
        var now = Now.Ticks;
        foreach (var (x, y, ends) in pairs)
        {
            if (now < ends && ((x == ga && y == gb) || (x == gb && y == ga))) return true; // never after EndsAt
        }

        return false;
    }

    public bool InWar(IPlayerEntity player)
    {
        ArgumentNullException.ThrowIfNull(player);
        var pairs = _running;
        if (pairs.Length == 0 || player.Player.GuildId is not { } guild) return false;
        var now = Now.Ticks;
        foreach (var (x, y, ends) in pairs)
        {
            if (now < ends && (x == guild || y == guild)) return true;
        }

        return false;
    }

    public bool Killed(IPlayerEntity killer, IPlayerEntity victim)
    {
        if (!AreEnemies(killer, victim)) return false;
        var mine = killer.Player.GuildId!.Value;
        var points = victim.Player.Level;
        var war = _wars.Find(w => w.Status == GuildWarStatus.OnWar && !w.Over && w.Has(mine) && w.Has(victim.Player.GuildId!.Value));
        if (war is null) return false;

        // a kill of a player the guild killed a moment ago scores less, then nothing (LadderRules.KillPoints)
        var key = (mine, victim.Player.Id);
        var known = war.Recent.TryGetValue(key, out var last);
        var recent = known && Now - last.At <= TimeSpan.FromMinutes(_options.RepeatKillMinutes) ? last.Times : 0;
        war.Recent[key] = (Now, recent + 1);
        var scored = LadderRules.KillPoints(points, recent);
        var fresh = known ? 0 : 1;
        ApplyPoint(war, mine, scored, fresh);
        Announce(Of(MessageKind.Point, war, m => (m.Guild, m.Points, m.NewKill) = (mine, scored, fresh)));
        return true;
    }

    public RestartRule Restart(RestartRule rule)
    {
        var wait = TimeSpan.FromSeconds(_options.WarRestartSeconds);
        if (wait > TimeSpan.Zero) rule = rule with { HereWait = wait, TownWait = wait };
        rule = rule with { HereFull = _options.WarRestartFull };
        return _options.WarRestartHere ? rule : rule with { HereAllowed = false };
    }

    private void PublishRunning() =>
        _running = _wars.Where(w => w.Status == GuildWarStatus.OnWar && !w.Over).Select(w => (w.A, w.B, w.EndsAt.Ticks)).ToArray();

    // ---- who is who -------------------------------------------------------------------------------------------

    /// <summary>A guild with a war that waits to start or runs (nothing else, a declaration does not hold a guild)</summary>
    internal bool IsAtWar(uint guild) => _wars.Exists(w => w.Open && w.Has(guild));

    private List<IPlayerEntity> MembersOf(params uint[] guilds)
    {
        var result = new List<IPlayerEntity>();
        foreach (var p in world.GetPlayers())
        {
            if (p.Player.GuildId is { } g && Array.IndexOf(guilds, g) >= 0) result.Add(p);
        }

        return result;
    }

    private async Task<GuildData?> GuildAsync(uint id)
    {
        await using var scope = scopes.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IGuildManager>().GetGuildByIdAsync(id, _stop.Token);
    }

    private bool CanFight(GuildData guild) => guild.Members.Length >= _options.WarMinMembers && guild.LadderPoints > 0;

    /// <summary>
    /// Minutes left before the pair can declare again, read from the rows of their last war or declaration that did not
    /// become one (so a restart and another core agree); 0 when they can
    /// </summary>
    private async Task<int> CoolMinutesAsync(uint a, uint b)
    {
        if (await _store.LastOverAsync(a, b, _stop.Token) is not { } over) return 0;
        var until = over.AddMinutes(_options.DeclareCooldownMinutes);
        return until <= Now ? 0 : (int)Math.Ceiling((until - Now).TotalMinutes);
    }

    // ---- the other cores ----------------------------------------------------------------------------------------

    private Message Of(MessageKind kind, War war, Action<Message>? more = null)
    {
        var message = new Message
        {
            OwnerCore = _id, Kind = kind, WarId = war.Id, A = war.A, B = war.B, NameA = war.NameA, NameB = war.NameB,
            OwnerA = war.OwnerA, OwnerB = war.OwnerB, DeclaredBy = war.DeclaredBy, Type = war.Type,
            ExpiresAt = war.ExpiresAt, StartsAt = war.StartsAt, EndsAt = war.EndsAt, ScoreA = war.ScoreA, ScoreB = war.ScoreB
        };
        more?.Invoke(message);
        return message;
    }

    private void Announce(Message message) => _ = AnnounceAsync(message);

    private async Task AnnounceAsync(Message message)
    {
        try
        {
            await cache.Shared.PublishAsync(Channel, message);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "A guild war change was not sent to the other cores ({Kind}, war {WarId})", message.Kind, message.WarId);
        }
    }

    /// <summary>What another core did, on the tick</summary>
    internal void Apply(Message m)
    {
        if (m.OwnerCore == _id) return;
        var war = _wars.Find(w => w.Id == m.WarId);
        switch (m.Kind)
        {
            case MessageKind.Gone:
                ApplyGone(m.Guild, m.Name);
                return;
            case MessageKind.Declared when war is null:
                war = new War(new StoredWar(m.WarId, m.A, m.B, m.NameA, m.NameB, m.DeclaredBy, m.Type, GuildWarStatus.Declared,
                    m.ExpiresAt, null, null, null, 0, 0, m.OwnerA, m.OwnerB));
                _wars.Add(war);
                NoteDeclared(war);
                return;
            case MessageKind.Started: // believed only if the database says the war runs
                _ = ApplyStartedMessageAsync(m);
                return;
        }

        if (war is null) return;
        switch (m.Kind)
        {
            case MessageKind.Accepted: ApplyAccepted(war, m.StartsAt, m.EndsAt); break;
            case MessageKind.Refused: ApplyRefused(war, m.Guild); break;
            case MessageKind.Expired: ApplyDropped(war, Texts.War.Expired, false); break;
            case MessageKind.Cancelled: ApplyDropped(war, Texts.War.Cancelled, false); break;
            case MessageKind.Point: ApplyPoint(war, m.Guild, m.Points, m.NewKill); break;
            case MessageKind.Ended: ApplyEnded(war, m); break;
        }
    }

    /// <summary>
    /// A <c>Started</c> from the cache: whoever can publish there could invent a war, so the war starts here only when the
    /// row says it runs; a war this core never heard of is built from the row, not from the message
    /// </summary>
    private async Task ApplyStartedMessageAsync(Message m)
    {
        try
        {
            var row = await _store.GetAsync(m.WarId, _stop.Token);
            if (row is not { Status: GuildWarStatus.OnWar }) return;
            var war = _wars.Find(w => w.Id == m.WarId);
            if (war is null)
            {
                war = new War(row with { Status = GuildWarStatus.Waiting });
                _wars.Add(war);
            }

            ApplyStarted(war);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "A started guild war from the cache could not be checked (war {WarId})", m.WarId);
        }
    }

    // ---- what a change does here: the war in memory and the players of this core --------------------------------

    /// <summary>The leader of the player's guild as the guild in memory has it now (a leader changed since the war began is the new one)</summary>
    private static bool IsLeaderNow(IPlayerEntity player) => player.Guild is { } guild && guild.OwnerId == player.Player.Id;

    private static void Tell(IPlayerEntity player, War war, GuildWarPhase phase)
    {
        var mine = player.Player.GuildId!.Value;
        player.Connection.Send(new GuildName { Id = war.Other(mine), Name = war.NameOf(war.Other(mine)) });
        player.Connection.Send(new GuildWarState { Guild = mine, Enemy = war.Other(mine), Type = war.Type, Phase = phase });
    }

    private static void SendList(IEnumerable<IPlayerEntity> to, IEnumerable<(uint A, uint B)> pairs, bool end)
    {
        var list = pairs.Select(p => new GuildWarPair { First = p.A, Second = p.B }).ToArray();
        if (list.Length == 0) return;
        foreach (var player in to)
        {
            if (end) player.Connection.Send(new GuildWarEndList { Pairs = list });
            else player.Connection.Send(new GuildWarList { Pairs = list });
        }
    }

    private void NoteDeclared(War war)
    {
        foreach (var member in MembersOf(war.A, war.B))
        {
            var mine = member.Player.GuildId!.Value;
            if (!IsLeaderNow(member)) continue;
            if (mine == war.DeclaredBy)
            {
                member.SendText(Texts.War.Declared, war.NameOf(war.Other(mine)));
                Tell(member, war, GuildWarPhase.SendDeclare);
            }
            else
            {
                member.SendText(Texts.War.Asked, war.NameOf(war.Other(mine)));
                Tell(member, war, GuildWarPhase.ReceiveDeclare);
            }
        }
    }

    private void ApplyAccepted(War war, DateTime starts, DateTime ends)
    {
        if (war.Status != GuildWarStatus.Declared) return;
        (war.Status, war.StartsAt, war.EndsAt) = (GuildWarStatus.Waiting, starts, ends);
        var seconds = (int)Math.Max(0, Math.Round((starts - Now).TotalSeconds));
        foreach (var member in MembersOf(war.A, war.B))
        {
            member.SendText(Texts.War.Accepted, war.NameA, war.NameB, seconds);
            Tell(member, war, GuildWarPhase.WaitStart);
        }
    }

    /// <summary>The war did not happen (run out, cancelled): out of memory, the pair cools down, the leaders (or every member) are told</summary>
    private void ApplyDropped(War war, Text text, bool everyone)
    {
        if (!_wars.Remove(war)) return;
        foreach (var member in MembersOf(war.A, war.B))
        {
            if (everyone || IsLeaderNow(member)) member.SendText(text, war.NameA, war.NameB);
        }
    }

    private void ApplyRefused(War war, uint by)
    {
        if (!_wars.Remove(war)) return;
        foreach (var member in MembersOf(war.A, war.B))
        {
            var mine = member.Player.GuildId!.Value;
            if (!IsLeaderNow(member)) continue;
            if (mine == by) member.SendText(Texts.War.Refused, war.NameOf(war.Other(mine)));
            else
            {
                member.SendText(Texts.War.RefusedBy, war.NameOf(by));
                Tell(member, war, GuildWarPhase.Refuse);
            }
        }
    }

    private void ApplyStarted(War war)
    {
        if (war.Status == GuildWarStatus.OnWar || !_wars.Contains(war)) return;
        war.Status = GuildWarStatus.OnWar;
        war.LastFlush = Now;
        PublishRunning();
        foreach (var member in MembersOf(war.A, war.B))
        {
            member.SendText(Texts.War.Started, war.NameOf(war.Other(member.Player.GuildId!.Value)), Math.Max(1, _options.WarSeconds / 60));
            Tell(member, war, GuildWarPhase.OnWar);
        }

        SendList(world.GetPlayers(), [(war.A, war.B)], end: false);
    }

    private void ApplyPoint(War war, uint guild, int points, int newKill)
    {
        if (!war.Has(guild) || war.Over) return; // no point after the time is up
        if (guild == war.A) (war.ScoreA, war.KillsA) = (war.ScoreA + points, war.KillsA + newKill);
        else (war.ScoreB, war.KillsB) = (war.ScoreB + points, war.KillsB + newKill);
        war.Dirty = true;
        var packet = new GuildWarPoint { Gaining = guild, Other = war.Other(guild), Points = war.ScoreOf(guild) };
        foreach (var member in MembersOf(war.A, war.B)) member.Connection.Send(packet);
    }

    private void ApplyEnded(War war, Message end)
    {
        if (!_wars.Remove(war)) return;
        (war.ScoreA, war.ScoreB) = (end.ScoreA, end.ScoreB);
        PublishRunning();
        foreach (var member in MembersOf(war.A, war.B))
        {
            var mine = member.Player.GuildId!.Value;
            var enemy = war.NameOf(war.Other(mine));
            var (own, theirs) = (war.ScoreOf(mine), war.ScoreOf(war.Other(mine)));
            if (end.Winner == 0) member.SendText(Texts.War.Draw, enemy, own, theirs);
            else
            {
                member.SendText(end.Winner == mine ? Texts.War.Won : Texts.War.Lost, enemy, own, theirs);
                member.SendText(Texts.War.Ladder, end.Winner == mine ? end.WinnerPoints : end.LoserPoints);
            }

            Tell(member, war, GuildWarPhase.End);
        }

        SendList(world.GetPlayers(), [(war.A, war.B)], end: true);
    }

    private void ApplyGone(uint guild, string name)
    {
        foreach (var war in _wars.Where(w => w.Has(guild)).ToArray())
        {
            _wars.Remove(war);
            if (war.Status == GuildWarStatus.Declared) continue;
            foreach (var member in MembersOf(war.Other(guild)))
            {
                member.SendText(Texts.War.Gone, name);
                Tell(member, war, GuildWarPhase.End);
            }

            if (war.Status == GuildWarStatus.OnWar) SendList(world.GetPlayers(), [(war.A, war.B)], end: true);
        }

        PublishRunning();
    }

    /// <summary>A guild was deleted (its rows are gone with it): the war ends with no result and the other guild is told, here and on the other cores</summary>
    public void GuildGone(uint guild, string name)
    {
        ApplyGone(guild, name);
        Announce(new Message { OwnerCore = _id, Kind = MessageKind.Gone, Guild = guild, Name = name });
    }

    /// <summary>A player who enters the world: the running wars, and the state of the player's own guild's war</summary>
    public void Enter(IPlayerEntity player)
    {
        SendList([player], _running.Select(x => (x.A, x.B)), end: false);
        if (player.Player.GuildId is not { } mine) return;
        foreach (var war in _wars.Where(w => w.Open && w.Has(mine)))
        {
            Tell(player, war, war.Status == GuildWarStatus.OnWar ? GuildWarPhase.OnWar : GuildWarPhase.WaitStart);
            if (war.Status != GuildWarStatus.OnWar) continue;
            player.Connection.Send(new GuildWarPoint { Gaining = mine, Other = war.Other(mine), Points = war.ScoreOf(mine) });
            player.Connection.Send(new GuildWarPoint { Gaining = war.Other(mine), Other = mine, Points = war.ScoreOf(war.Other(mine)) });
        }
    }

    // ---- the clock --------------------------------------------------------------------------------------------

    /// <summary>Once a second on the tick: declarations that ran out, wars that start or end, scores to write</summary>
    internal void Advance()
    {
        var now = Now;
        foreach (var key in _paced.Where(x => x.Value <= now).Select(x => x.Key).ToArray()) _paced.Remove(key);

        // the time is up: the war leaves the running pairs at once, before anything is written (a slow or refused write,
        // or a core that lost the race to end it, changes nothing about the hits)
        var over = false;
        foreach (var war in _wars)
        {
            if (war.Status != GuildWarStatus.OnWar || war.Over || now < war.EndsAt) continue;
            war.Over = true;
            over = true;
        }

        if (over) PublishRunning();
        foreach (var war in _wars.ToArray())
        {
            if (war.Busy) continue;
            switch (war.Status)
            {
                case GuildWarStatus.Declared when now >= war.ExpiresAt:
                    Run(war, () => ExpireAsync(war));
                    break;
                case GuildWarStatus.Waiting when now >= war.StartsAt:
                    Run(war, () => StartAsync(war));
                    break;
                case GuildWarStatus.OnWar when war.Over:
                    Run(war, () => EndAsync(war));
                    break;
                case GuildWarStatus.OnWar when war.Dirty && now - war.LastFlush >= FlushEvery:
                    war.Dirty = false;
                    war.LastFlush = now;
                    Run(war, () => FlushAsync(war));
                    break;
            }
        }
    }

    private void Run(War war, Func<Task> work)
    {
        war.Busy = true;
        _ = FinishAsync();

        async Task FinishAsync()
        {
            try
            {
                await work();
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Guild war {WarId} could not be advanced", war.Id);
            }
            finally
            {
                war.Busy = false;
            }
        }
    }

    // each core does what its clock says; the database lets one do the change and the others apply the same result
    private async Task ExpireAsync(War war)
    {
        await _store.DropAsync(war.Id, Now, _stop.Token);
        ApplyDropped(war, Texts.War.Expired, false);
    }

    private async Task StartAsync(War war)
    {
        var (a, b) = (await GuildAsync(war.A), await GuildAsync(war.B));
        if (a is null || b is null || a.Members.Length < _options.WarMinMembers || b.Members.Length < _options.WarMinMembers)
        {
            await _store.DropAsync(war.Id, Now, _stop.Token);
            ApplyDropped(war, Texts.War.Cancelled, true);
            return;
        }

        if (await _store.StartAsync(war.Id, _stop.Token))
        {
            ApplyStarted(war);
            await AnnounceAsync(Of(MessageKind.Started, war));
            return;
        }

        // another core started it, or it is gone (staff delete): read the state
        switch ((await _store.StateAsync(war.Id, _stop.Token))?.Status)
        {
            case GuildWarStatus.OnWar:
                ApplyStarted(war);
                break;
            case null or GuildWarStatus.Dropped:
                _wars.Remove(war);
                break;
        }
    }

    private async Task FlushAsync(War war)
    {
        try
        {
            await _store.SaveScoresAsync(war.Id, war.ScoreA, war.ScoreB, war.KillsA, war.KillsB, _stop.Token);
        }
        catch
        {
            war.Dirty = true; // written again with the next flush
            throw;
        }
    }

    private async Task EndAsync(War war)
    {
        var end = await _store.EndAsync(war.Id, war.ScoreA, war.ScoreB, war.KillsA, war.KillsB, _options.LadderMinKills, Now,
            TimeSpan.FromHours(_options.LadderRepeatHours), _stop.Token);
        if (end is null)
        {
            // another core ended it and its message is on the way; if it never comes, this core lets the war go quietly
            if (++war.EndMisses >= 5 && _wars.Remove(war)) PublishRunning();
            return;
        }

        var message = Of(MessageKind.Ended, war, m => (m.Winner, m.WinnerPoints, m.LoserPoints) = (end.Winner ?? 0, end.WinnerPoints, end.LoserPoints));
        ApplyEnded(war, message);
        await AnnounceAsync(message);
    }
}
