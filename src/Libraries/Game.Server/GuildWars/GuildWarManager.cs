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
/// </summary>
internal sealed class GuildWarManager(ILogger<GuildWarManager> logger, IServiceScopeFactory scopes, IOptions<GameOptions> options,
    IWorld world, SimulationThread? simulation = null, TimeProvider? time = null) : IGuildWarRules, ILoadable, IDisposable
{
    private sealed class War(StoredWar stored)
    {
        public uint Id { get; set; } = stored.Id;
        public uint A { get; } = stored.GuildA;
        public uint B { get; } = stored.GuildB;
        public string NameA { get; } = stored.NameA;
        public string NameB { get; } = stored.NameB;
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
    private readonly List<War> _wars = []; // the wars that are not ended (tick only)
    private readonly HashSet<uint> _busy = []; // guilds with a declare or an answer in flight (tick only)
    private readonly Dictionary<(uint, uint), DateTime> _cool = []; // pair -> until (tick only)
    private (uint A, uint B)[] _running = []; // read by every hit; replaced, never changed

    private DateTime Now => _time.GetUtcNow().UtcDateTime;

    public async Task LoadAsync(CancellationToken token = default)
    {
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
        var war = _wars.Find(w => w.Status == GuildWarStatus.OnWar && w.Has(mine) && w.Has(victim.Player.GuildId!.Value));
        if (war is null) return false;

        var points = victim.Player.Level;
        if (mine == war.A) war.ScoreA += points;
        else war.ScoreB += points;
        war.Dirty = true;
        var packet = new GuildWarPoint { Gaining = mine, Other = war.Other(mine), Points = war.ScoreOf(mine) };
        foreach (var member in MembersOf(war.A, war.B)) member.Connection.Send(packet);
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

    // ---- telling players --------------------------------------------------------------------------------------

    private static void Tell(IPlayerEntity player, War war, GuildWarPhase phase)
    {
        var mine = player.Player.GuildId!.Value;
        player.Connection.Send(new GuildName { Id = war.Other(mine), Name = war.NameOf(war.Other(mine)) });
        player.Connection.Send(new GuildWarState { Guild = mine, Enemy = war.Other(mine), Type = war.Type, Phase = phase });
    }

    private void TellMembers(War war, GuildWarPhase phase)
    {
        foreach (var member in MembersOf(war.A, war.B)) Tell(member, war, phase);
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

    private IPlayerEntity? LeaderOf(GuildData guild) => world.GetPlayerByPid(guild.OwnerId);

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

            if (LeaderOf(target) is not { } theirLeader)
            {
                leader.SendText(Texts.WarLeaderOffline, target.Name);
                return;
            }

            var now = Now;
            var id = await _store.DeclareAsync(mine, target.Id, mine, (byte)type, now, now.AddMinutes(_options.DeclarationMinutes), _stop.Token);
            if (id == 0)
            {
                leader.SendText(Texts.WarAlready);
                return;
            }

            var (a, b) = mine < target.Id ? (own, target) : (target, own);
            var war = new War(new StoredWar(id, a.Id, b.Id, a.Name, b.Name, mine, (byte)type, GuildWarStatus.Declared,
                now.AddMinutes(_options.DeclarationMinutes), null, null, null, 0, 0));
            _wars.Add(war);
            leader.SendText(Texts.WarDeclared, target.Name);
            Tell(leader, war, GuildWarPhase.SendDeclare);
            theirLeader.SendText(Texts.WarAsked, own.Name);
            Tell(theirLeader, war, GuildWarPhase.ReceiveDeclare);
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
                await DropAsync(war, theirs, own, Texts.WarExpired);
                return;
            }

            if (theirs is null || IsAtWar(mine) || IsAtWar(other) || !CanFight(own) || !CanFight(theirs))
            {
                await DropAsync(war, theirs, own, Texts.WarCancelled);
                return;
            }

            var starts = Now.AddSeconds(_options.WarStartSeconds);
            var ends = starts.AddMinutes(_options.WarMinutes);
            if (!await _store.AcceptAsync(war.Id, starts, ends, _stop.Token))
            {
                _wars.Remove(war);
                leader.SendText(Texts.WarFailed);
                return;
            }

            (war.Status, war.StartsAt, war.EndsAt) = (GuildWarStatus.Waiting, starts, ends);
            foreach (var member in MembersOf(war.A, war.B))
            {
                member.SendText(Texts.WarAccepted, war.NameA, war.NameB, _options.WarStartSeconds);
                Tell(member, war, GuildWarPhase.WaitStart);
            }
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
            _wars.Remove(war);
            Cool(war.A, war.B);
            leader.SendText(Texts.WarRefused, war.NameOf(war.Other(mine)));
            var asker = await GuildAsync(war.Other(mine));
            if (asker is not null && LeaderOf(asker) is { } theirLeader)
            {
                theirLeader.SendText(Texts.WarRefusedBy, war.NameOf(mine));
                Tell(theirLeader, war, GuildWarPhase.Refuse);
            }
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

    /// <summary>Drops a war that did not happen and tells the leaders of both guilds (and cools the pair)</summary>
    private async Task DropAsync(War war, GuildData? first, GuildData? second, Text text)
    {
        await _store.DeleteAsync(war.Id, _stop.Token);
        _wars.Remove(war);
        Cool(war.A, war.B);
        foreach (var guild in new[] { first, second })
        {
            if (guild is null || LeaderOf(guild) is not { } leader) continue;
            leader.SendText(text, war.NameA, war.NameB);
        }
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

    private async Task ExpireAsync(War war)
    {
        await DropAsync(war, await GuildAsync(war.A), await GuildAsync(war.B), Texts.WarExpired);
    }

    private async Task StartAsync(War war)
    {
        var (a, b) = (await GuildAsync(war.A), await GuildAsync(war.B));
        if (a is null || b is null || a.Members.Length < _options.WarMinMembers || b.Members.Length < _options.WarMinMembers)
        {
            await _store.DeleteAsync(war.Id, _stop.Token);
            _wars.Remove(war);
            Cool(war.A, war.B);
            foreach (var member in MembersOf(war.A, war.B)) member.SendText(Texts.WarCancelled, war.NameA, war.NameB);
            return;
        }

        if (!await _store.StartAsync(war.Id, _stop.Token))
        {
            _wars.Remove(war); // gone (another core, or a staff delete)
            return;
        }

        war.Status = GuildWarStatus.OnWar;
        war.LastFlush = Now;
        PublishRunning();
        foreach (var member in MembersOf(war.A, war.B))
        {
            member.SendText(Texts.WarStarted, war.NameOf(war.Other(member.Player.GuildId!.Value)), _options.WarMinutes);
            Tell(member, war, GuildWarPhase.OnWar);
        }

        SendList(world.GetPlayers(), [(war.A, war.B)], end: false);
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
        _wars.Remove(war);
        PublishRunning();
        if (end is null) return; // ended by another core, or gone
        Cool(war.A, war.B);
        foreach (var member in MembersOf(war.A, war.B))
        {
            var mine = member.Player.GuildId!.Value;
            var enemy = war.NameOf(war.Other(mine));
            var (own, theirs) = (war.ScoreOf(mine), war.ScoreOf(war.Other(mine)));
            if (end.Winner is null) member.SendText(Texts.WarDraw, enemy, own, theirs);
            else
            {
                member.SendText(end.Winner == mine ? Texts.WarWon : Texts.WarLost, enemy, own, theirs);
                member.SendText(Texts.WarLadder, end.Winner == mine ? end.WinnerPoints : end.LoserPoints);
            }

            Tell(member, war, GuildWarPhase.End);
        }

        SendList(world.GetPlayers(), [(war.A, war.B)], end: true);
    }

    /// <summary>A guild was deleted (its rows are gone with it): the war ends with no result and the other guild is told</summary>
    public void GuildGone(uint guild, string name)
    {
        foreach (var war in _wars.Where(w => w.Has(guild)).ToArray())
        {
            _wars.Remove(war);
            if (war.Status == GuildWarStatus.Declared) continue;
            var other = war.Other(guild);
            foreach (var member in MembersOf(other))
            {
                member.SendText(Texts.WarGone, name);
                Tell(member, war, GuildWarPhase.End);
            }

            if (war.Status == GuildWarStatus.OnWar) SendList(world.GetPlayers(), [(war.A, war.B)], end: true);
        }

        PublishRunning();
    }
}
