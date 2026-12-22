using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Pallasite.API;
using Pallasite.API.Game.Guild;
using Pallasite.API.Game.World;
using Pallasite.API.Packets.Guild;
using Pallasite.Game.Extensions;
using Pallasite.Game.Persistence.Entities.Guilds;

namespace Pallasite.Game.GuildWars;

/// <summary>What the hit rule and the death rule ask of the guild wars (the wars are decided by <see cref="GuildWarManager"/>)</summary>
public interface IGuildWarRules
{
    /// <summary>The two players belong to guilds that fight a running war with each other</summary>
    bool AreEnemies(IPlayerEntity a, IPlayerEntity b);

    /// <summary>
    /// A player killed another one: if their guilds fight a running war, the killer's guild scores the victim's level.
    /// <c>true</c> when it was a war kill (which costs no alignment).
    /// </summary>
    bool Killed(IPlayerEntity killer, IPlayerEntity victim);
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
internal sealed class GuildWarManager(ILogger<GuildWarManager> logger, ICacheManager cache, IServiceScopeFactory scopes,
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
        public bool Dirty { get; set; }
        public bool Busy { get; set; }
        public int EndMisses { get; set; }
        public DateTime LastFlush { get; set; }

        public bool Open => Status is GuildWarStatus.Waiting or GuildWarStatus.OnWar;
        public uint Target => DeclaredBy == A ? B : A;
        public bool Has(uint guild) => guild == A || guild == B;
        public uint Other(uint guild) => guild == A ? B : A;
        public string NameOf(uint guild) => guild == A ? NameA : NameB;
        public uint OwnerOf(uint guild) => guild == A ? OwnerA : OwnerB;
        public int ScoreOf(uint guild) => guild == A ? ScoreA : ScoreB;
    }

    private static readonly TimeSpan FlushEvery = TimeSpan.FromSeconds(10);
    private readonly GuildOptions _options = options.Value.Guild;
    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly GuildWarStore _store = new(scopes);
    private readonly CancellationTokenSource _stop = new();
    private readonly Guid _id = Guid.NewGuid();
    private readonly List<War> _wars = []; // the wars that are not ended (tick only)
    private readonly HashSet<uint> _busy = []; // guilds with a declare or an answer in flight (tick only)
    private readonly Dictionary<(uint, uint), DateTime> _cool = []; // pair -> until (tick only)
    private (uint A, uint B)[] _running = []; // read by every hit; replaced, never changed

    private DateTime Now => _time.GetUtcNow().UtcDateTime;

    public async Task LoadAsync(CancellationToken token = default)
    {
        var subscriber = cache.Shared.Subscribe();
        subscriber.Register<Message>(Channel, message => OnTheTick(() => Apply(message)));
        subscriber.Listen();
        await LoadWarsAsync(token);
        _ = TickLoopAsync(_stop.Token);
    }

    /// <summary>The wars that are not ended come back into memory; the clock then starts or ends the ones whose time passed</summary>
    internal async Task LoadWarsAsync(CancellationToken token = default)
    {
        foreach (var stored in await _store.LoadAsync(token)) _wars.Add(new War(stored));
        PublishRunning();
    }

    /// <summary>A war is being written or sent right now (tests wait for it)</summary>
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
            while (await timer.WaitForNextTickAsync(token)) OnTheTick(Advance);
        }
        catch (OperationCanceledException)
        {
        }
    }

    // ---- the hit rule ---------------------------------------------------------------------------------------

    public bool AreEnemies(IPlayerEntity a, IPlayerEntity b)
    {
        var pairs = _running;
        if (pairs.Length == 0) return false;
        if (a.Player.GuildId is not { } ga || b.Player.GuildId is not { } gb || ga == gb) return false;
        foreach (var (x, y) in pairs)
        {
            if ((x == ga && y == gb) || (x == gb && y == ga)) return true;
        }

        return false;
    }

    public bool Killed(IPlayerEntity killer, IPlayerEntity victim)
    {
        if (!AreEnemies(killer, victim)) return false;
        var mine = killer.Player.GuildId!.Value;
        var points = victim.Player.Level;
        var war = _wars.Find(w => w.Status == GuildWarStatus.OnWar && w.Has(mine) && w.Has(victim.Player.GuildId!.Value));
        if (war is null) return false;

        ApplyPoint(war, mine, points);
        Announce(Of(MessageKind.Point, war, m => (m.Guild, m.Points) = (mine, points)));
        return true;
    }

    private void PublishRunning() =>
        _running = _wars.Where(w => w.Status == GuildWarStatus.OnWar).Select(w => (w.A, w.B)).ToArray();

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

    private static (uint, uint) Pair(uint a, uint b) => a < b ? (a, b) : (b, a);

    private bool Cooling(uint a, uint b, out int minutes)
    {
        minutes = 0;
        if (!_cool.TryGetValue(Pair(a, b), out var until) || until <= Now) return false;
        minutes = (int)Math.Ceiling((until - Now).TotalMinutes);
        return true;
    }

    private void Cool(uint a, uint b) => _cool[Pair(a, b)] = Now.AddMinutes(_options.DeclareCooldownMinutes);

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
    private void Apply(Message m)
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
            case MessageKind.Started when war is null: // this core never heard of it: it starts from the message
                war = new War(new StoredWar(m.WarId, m.A, m.B, m.NameA, m.NameB, m.DeclaredBy, m.Type, GuildWarStatus.Waiting,
                    m.ExpiresAt, m.StartsAt, m.EndsAt, null, m.ScoreA, m.ScoreB, m.OwnerA, m.OwnerB));
                _wars.Add(war);
                break;
        }

        if (war is null) return;
        switch (m.Kind)
        {
            case MessageKind.Accepted: ApplyAccepted(war, m.StartsAt, m.EndsAt); break;
            case MessageKind.Refused: ApplyRefused(war, m.Guild); break;
            case MessageKind.Expired: ApplyDropped(war, Texts.WarExpired, false); break;
            case MessageKind.Cancelled: ApplyDropped(war, Texts.WarCancelled, false); break;
            case MessageKind.Started: ApplyStarted(war); break;
            case MessageKind.Point: ApplyPoint(war, m.Guild, m.Points); break;
            case MessageKind.Ended: ApplyEnded(war, m); break;
        }
    }

    // ---- what a change does here: the war in memory and the players of this core --------------------------------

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
            if (member.Player.Id != war.OwnerOf(mine)) continue;
            if (mine == war.DeclaredBy)
            {
                member.SendText(Texts.WarDeclared, war.NameOf(war.Other(mine)));
                Tell(member, war, GuildWarPhase.SendDeclare);
            }
            else
            {
                member.SendText(Texts.WarAsked, war.NameOf(war.Other(mine)));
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
            member.SendText(Texts.WarAccepted, war.NameA, war.NameB, seconds);
            Tell(member, war, GuildWarPhase.WaitStart);
        }
    }

    /// <summary>The war did not happen (run out, cancelled): out of memory, the pair cools down, the leaders (or every member) are told</summary>
    private void ApplyDropped(War war, Text text, bool everyone)
    {
        if (!_wars.Remove(war)) return;
        Cool(war.A, war.B);
        foreach (var member in MembersOf(war.A, war.B))
        {
            if (everyone || member.Player.Id == war.OwnerOf(member.Player.GuildId!.Value)) member.SendText(text, war.NameA, war.NameB);
        }
    }

    private void ApplyRefused(War war, uint by)
    {
        if (!_wars.Remove(war)) return;
        Cool(war.A, war.B);
        foreach (var member in MembersOf(war.A, war.B))
        {
            var mine = member.Player.GuildId!.Value;
            if (member.Player.Id != war.OwnerOf(mine)) continue;
            if (mine == by) member.SendText(Texts.WarRefused, war.NameOf(war.Other(mine)));
            else
            {
                member.SendText(Texts.WarRefusedBy, war.NameOf(by));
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
            member.SendText(Texts.WarStarted, war.NameOf(war.Other(member.Player.GuildId!.Value)), Math.Max(1, _options.WarSeconds / 60));
            Tell(member, war, GuildWarPhase.OnWar);
        }

        SendList(world.GetPlayers(), [(war.A, war.B)], end: false);
    }

    private void ApplyPoint(War war, uint guild, int points)
    {
        if (!war.Has(guild)) return;
        if (guild == war.A) war.ScoreA += points;
        else war.ScoreB += points;
        war.Dirty = true;
        var packet = new GuildWarPoint { Gaining = guild, Other = war.Other(guild), Points = war.ScoreOf(guild) };
        foreach (var member in MembersOf(war.A, war.B)) member.Connection.Send(packet);
    }

    private void ApplyEnded(War war, Message end)
    {
        if (!_wars.Remove(war)) return;
        (war.ScoreA, war.ScoreB) = (end.ScoreA, end.ScoreB);
        PublishRunning();
        Cool(war.A, war.B);
        foreach (var member in MembersOf(war.A, war.B))
        {
            var mine = member.Player.GuildId!.Value;
            var enemy = war.NameOf(war.Other(mine));
            var (own, theirs) = (war.ScoreOf(mine), war.ScoreOf(war.Other(mine)));
            if (end.Winner == 0) member.SendText(Texts.WarDraw, enemy, own, theirs);
            else
            {
                member.SendText(end.Winner == mine ? Texts.WarWon : Texts.WarLost, enemy, own, theirs);
                member.SendText(Texts.WarLadder, end.Winner == mine ? end.WinnerPoints : end.LoserPoints);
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
                member.SendText(Texts.WarGone, name);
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
        SendList([player], _running, end: false);
        if (player.Player.GuildId is not { } mine) return;
        foreach (var war in _wars.Where(w => w.Open && w.Has(mine)))
        {
            Tell(player, war, war.Status == GuildWarStatus.OnWar ? GuildWarPhase.OnWar : GuildWarPhase.WaitStart);
            if (war.Status != GuildWarStatus.OnWar) continue;
            player.Connection.Send(new GuildWarPoint { Gaining = mine, Other = war.Other(mine), Points = war.ScoreOf(mine) });
            player.Connection.Send(new GuildWarPoint { Gaining = war.Other(mine), Other = mine, Points = war.ScoreOf(war.Other(mine)) });
        }
    }

    // ---- the commands -----------------------------------------------------------------------------------------

    /// <summary><c>/war name [type]</c>: the leader declares a war on a guild</summary>
    public async Task DeclareAsync(IPlayerEntity leader, string targetName, int type)
    {
        if (leader.Player.GuildId is not { } mine)
        {
            leader.SendText(Texts.WarNoGuild);
            return;
        }

        if (type != 0)
        {
            leader.SendText(Texts.WarTypeUnavailable);
            return;
        }

        if (!_busy.Add(mine))
        {
            leader.SendText(Texts.WarBusyNow);
            return;
        }

        try
        {
            var own = await GuildAsync(mine);
            if (own is null)
            {
                leader.SendText(Texts.WarNoGuild);
                return;
            }

            if (own.OwnerId != leader.Player.Id)
            {
                leader.SendText(Texts.WarNotLeader);
                return;
            }

            if (IsAtWar(mine) || _wars.Exists(w => w.Status == GuildWarStatus.Declared && w.DeclaredBy == mine))
            {
                leader.SendText(Texts.WarOwnBusy);
                return;
            }

            GuildData? target;
            await using (var scope = scopes.CreateAsyncScope())
            {
                target = await scope.ServiceProvider.GetRequiredService<IGuildManager>().GetGuildByNameAsync(targetName, _stop.Token);
            }

            if (target is null)
            {
                leader.SendText(Texts.WarUnknownGuild, targetName);
                return;
            }

            if (target.Id == mine)
            {
                leader.SendText(Texts.WarSelf);
                return;
            }

            if (IsAtWar(target.Id))
            {
                leader.SendText(Texts.WarTargetBusy, target.Name);
                return;
            }

            if (_wars.Exists(w => w.Has(mine) && w.Has(target.Id)))
            {
                leader.SendText(Texts.WarAlready);
                return;
            }

            if (Cooling(mine, target.Id, out var minutes))
            {
                leader.SendText(Texts.WarCooldown, minutes, target.Name);
                return;
            }

            if (!CanFight(own))
            {
                leader.SendText(Texts.WarCannotFightOwn, _options.WarMinMembers);
                return;
            }

            if (!CanFight(target))
            {
                leader.SendText(Texts.WarCannotFightTheirs, target.Name, _options.WarMinMembers);
                return;
            }

            // ponytail: the target's leader must be on this core; a leader on another core reads as offline
            if (world.GetPlayerByPid(target.OwnerId) is null)
            {
                leader.SendText(Texts.WarLeaderOffline, target.Name);
                return;
            }

            var now = Now;
            var expires = now.AddMinutes(_options.DeclarationMinutes);
            var id = await _store.DeclareAsync(mine, target.Id, mine, (byte)type, now, expires, _stop.Token);
            if (id == 0)
            {
                leader.SendText(Texts.WarAlready);
                return;
            }

            var (a, b) = mine < target.Id ? (own, target) : (target, own);
            var war = new War(new StoredWar(id, a.Id, b.Id, a.Name, b.Name, mine, (byte)type, GuildWarStatus.Declared,
                expires, null, null, null, 0, 0, a.OwnerId, b.OwnerId));
            _wars.Add(war);
            NoteDeclared(war);
            await AnnounceAsync(Of(MessageKind.Declared, war));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Declaring a guild war failed for guild {GuildId}", mine);
            leader.SendText(Texts.WarFailed);
        }
        finally
        {
            _busy.Remove(mine);
        }
    }

    /// <summary><c>/war name</c> when the guild was asked: the leader accepts the declaration of the guild called <paramref name="name"/></summary>
    public async Task AcceptAsync(IPlayerEntity leader, string name)
    {
        if (leader.Player.GuildId is not { } mine) return;
        if (!_busy.Add(mine))
        {
            leader.SendText(Texts.WarBusyNow);
            return;
        }

        try
        {
            var war = FindDeclaration(mine, name);
            if (war is null)
            {
                leader.SendText(Texts.WarNoDeclaration, name);
                return;
            }

            var own = await GuildAsync(mine);
            if (own?.OwnerId != leader.Player.Id)
            {
                leader.SendText(Texts.WarNotLeader);
                return;
            }

            var other = war.Other(mine);
            var theirs = await GuildAsync(other);
            if (Now >= war.ExpiresAt || war.Status != GuildWarStatus.Declared)
            {
                await DropAsync(war, MessageKind.Expired, Texts.WarExpired);
                return;
            }

            if (theirs is null || IsAtWar(mine) || IsAtWar(other) || !CanFight(own) || !CanFight(theirs))
            {
                await DropAsync(war, MessageKind.Cancelled, Texts.WarCancelled);
                return;
            }

            var starts = Now.AddSeconds(_options.WarStartSeconds);
            var ends = starts.AddSeconds(_options.WarSeconds);
            if (!await _store.AcceptAsync(war.Id, starts, ends, _stop.Token))
            {
                _wars.Remove(war);
                leader.SendText(Texts.WarFailed);
                return;
            }

            ApplyAccepted(war, starts, ends);
            await AnnounceAsync(Of(MessageKind.Accepted, war));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Accepting a guild war failed for guild {GuildId}", mine);
            leader.SendText(Texts.WarFailed);
        }
        finally
        {
            _busy.Remove(mine);
        }
    }

    private War? FindDeclaration(uint mine, string name) => _wars.Find(w =>
        w.Status == GuildWarStatus.Declared && w.Target == mine &&
        string.Equals(w.NameOf(w.Other(mine)), name, StringComparison.OrdinalIgnoreCase));

    /// <summary>Whether the guild is asked by a declaration that is still there (for the one command that does both)</summary>
    public bool HasDeclarationFor(IPlayerEntity leader, string name) =>
        leader.Player.GuildId is { } mine && FindDeclaration(mine, name) is not null;

    /// <summary><c>/nowar name</c>: the leader of the asked guild refuses</summary>
    public async Task RefuseAsync(IPlayerEntity leader, string name)
    {
        if (leader.Player.GuildId is not { } mine) return;
        var war = FindDeclaration(mine, name);
        if (war is null)
        {
            leader.SendText(Texts.WarNoDeclaration, name);
            return;
        }

        if (war.Busy) return;
        war.Busy = true;
        try
        {
            var own = await GuildAsync(mine);
            if (own?.OwnerId != leader.Player.Id)
            {
                leader.SendText(Texts.WarNotLeader);
                return;
            }

            await _store.DeleteAsync(war.Id, _stop.Token);
            ApplyRefused(war, mine);
            await AnnounceAsync(Of(MessageKind.Refused, war, m => m.Guild = mine));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Refusing a guild war failed for guild {GuildId}", mine);
            leader.SendText(Texts.WarFailed);
        }
        finally
        {
            war.Busy = false;
        }
    }

    /// <summary>Drops a war that did not happen because of an answer and tells the leaders of both guilds (here and on the other cores)</summary>
    private async Task DropAsync(War war, MessageKind kind, Text text)
    {
        await _store.DeleteAsync(war.Id, _stop.Token);
        ApplyDropped(war, text, false);
        await AnnounceAsync(Of(kind, war));
    }

    // ---- the clock --------------------------------------------------------------------------------------------

    /// <summary>Once a second on the tick: declarations that ran out, wars that start or end, scores to write</summary>
    internal void Advance()
    {
        var now = Now;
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
                case GuildWarStatus.OnWar when now >= war.EndsAt:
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
        await _store.DeleteAsync(war.Id, _stop.Token);
        ApplyDropped(war, Texts.WarExpired, false);
    }

    private async Task StartAsync(War war)
    {
        var (a, b) = (await GuildAsync(war.A), await GuildAsync(war.B));
        if (a is null || b is null || a.Members.Length < _options.WarMinMembers || b.Members.Length < _options.WarMinMembers)
        {
            await _store.DeleteAsync(war.Id, _stop.Token);
            ApplyDropped(war, Texts.WarCancelled, true);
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
            case null:
                _wars.Remove(war);
                break;
        }
    }

    private async Task FlushAsync(War war)
    {
        try
        {
            await _store.SaveScoresAsync(war.Id, war.ScoreA, war.ScoreB, _stop.Token);
        }
        catch
        {
            war.Dirty = true; // written again with the next flush
            throw;
        }
    }

    private async Task EndAsync(War war)
    {
        var end = await _store.EndAsync(war.Id, war.ScoreA, war.ScoreB, Now, TimeSpan.FromHours(_options.LadderRepeatHours), _stop.Token);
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
