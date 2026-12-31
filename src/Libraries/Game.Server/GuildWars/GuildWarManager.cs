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
using Pallasite.Game.World.Entities;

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

    /// <summary>The name of the guild of the war on a map that this player is asked to go into now, or null</summary>
    string? Offered(IPlayerEntity player) => null;

    /// <summary>The player said yes: into the war's copy of the map</summary>
    void Join(IPlayerEntity player) { }
}

/// <summary>
/// The guild wars (S2-32, docs/design/guilds/guild-wars.md): declaring, answering, starting, scoring and ending the field war
/// between two guilds. The state is in memory and is changed on the tick only; every change is first written by an
/// awaited call of <see cref="GuildWarStore"/> (off the tick, the continuation comes back to it), so a restart loses
/// at most the scores of the last ten seconds. The hit rule reads a copy of the running pairs (<see cref="GuildWarBook.Running"/>),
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
/// <para>
/// This class is the door: the start, the rules the hits ask, the messages of the other cores and who enters. The parts: <see cref="GuildWarBook"/> (the
/// wars in memory), <see cref="GuildWarDeclarations"/> (the commands), <see cref="GuildWarClock"/> (the timers), <see cref="GuildWarScore"/> (score and ladder).
/// </para>
/// </summary>
internal sealed class GuildWarManager : IGuildWarRules, ILoadable, IDisposable
{
    internal const string Channel = "guild:war";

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

    private readonly TimeProvider _time;
    private readonly ILogger<GuildWarManager> _logger;
    private readonly ICacheManager _cache;
    private readonly IWorld _world;
    private readonly SimulationThread? _simulation;
    private readonly GuildWarBook _book;
    private readonly GuildWarDeclarations _declarations;
    private readonly GuildWarScore _score;
    private readonly GuildWarClock _clock;
    private readonly GuildWarFlags _flags;

    public GuildWarManager(ILogger<GuildWarManager> logger, ICacheManager cache, IServiceScopeFactory scopes,
        IOptions<GameOptions> options, IWorld world, SimulationThread? simulation = null, TimeProvider? time = null, Channels.ChannelInfo? channel = null)
    {
        (_logger, _cache, _world, _simulation, _time) = (logger, cache, world, simulation, time ?? TimeProvider.System);
        _book = new GuildWarBook(logger, cache, scopes, options.Value.Guild, world, _time, channel ?? Channels.ChannelInfo.Default);
        _declarations = new GuildWarDeclarations(logger, _book, scopes, world);
        _score = new GuildWarScore(_book, world);
        _clock = new GuildWarClock(logger, _book, _declarations, _score);
        _flags = new GuildWarFlags(_book, _score);
    }

    /// <summary>Seconds between two tries to read the wars again after the read at start failed</summary>
    internal const int LoadRetrySeconds = 5;

    /// <summary>Where the wars are read from (the store; a test replaces it)</summary>
    internal Func<CancellationToken, Task<StoredWar[]>>? ReadWars { get; set; }

    public async Task LoadAsync(CancellationToken token = default)
    {
        var subscriber = _cache.Shared.Subscribe();
        subscriber.Register<Message>(Channel, message => OnTheTick(() => Apply(message)));
        subscriber.Listen();
        _book.Loaded = false;
        try
        {
            await LoadWarsAsync(token);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            // the loop tries again every few seconds; until it works a war is not declared
            _logger.LogError(e, "The guild wars could not be read at start; trying again every {Seconds} s", LoadRetrySeconds);
        }

        _ = TickLoopAsync(_book.Stop);
        _ = FlagLoopAsync(_book.Stop);
    }

    /// <summary>The wars that are not ended come back into memory; the clock then starts or ends the ones whose time passed</summary>
    internal async Task LoadWarsAsync(CancellationToken token = default)
    {
        var wars = await (ReadWars ?? _book.Store.LoadAsync)(token);
        OnTheTick(() =>
        {
            // a war that a message already put in memory before this read is not added twice
            foreach (var stored in wars)
            {
                if (_book.Wars.Exists(w => w.Id == stored.Id)) continue;
                var orphan = stored.Type != 0 && stored.Status is GuildWarStatus.Waiting or GuildWarStatus.OnWar;
                _book.Wars.Add(new War(stored) { Orphan = orphan });
            }

            _book.PublishRunning();
            _book.Loaded = true;
        });
    }

    public string? Offered(IPlayerEntity player) =>
        _book.OfferedTo(player) is { } war ? war.NameOf(war.Other(player.Player.GuildId!.Value)) : null;

    public void Join(IPlayerEntity asked)
    {
        if (asked is not PlayerEntity player) return;
        if (player.InDuel)
        {
            player.SendText(Texts.Refusal.Duel);
            return;
        }

        if (_book.OfferedTo(player) is not { Copy: { } copy } war || _world is not World.World world)
        {
            player.SendText(Texts.War.JoinClosed);
            return;
        }

        // the list of a dungeon's entry: a trade, a shop, a dialog...
        if (player.WhyNot(Activity.Dungeon) is { } why)
        {
            if (why.Text is { } text) player.SendText(text);
            return;
        }

        // and, for a war's entry, a fight just now, as for the scroll of return: the way in is no escape
        if (player.FightSecondsLeft is > 0 and var fight)
        {
            player.SendText(Texts.Travel.InAFight, fight);
            return;
        }

        var (ex, ey) = war.Landing(player.Player.GuildId!.Value, copy);
        var entry = (ex, ey);
        if (world.Enter(player.Player.Id, copy, entry, (player.PositionX, player.PositionY)) is not { } place)
        {
            player.SendText(Texts.War.JoinClosed);
            return;
        }
        // a fallen member stands up where he fell at once, or at his side's place after a wait, with the whole life either way
        var here = war.Type == War.FlagType ? TimeSpan.FromSeconds(2) : TimeSpan.Zero;
        place.Restart = new RestartRule(here, TimeSpan.FromSeconds(7), Town: entry, HereFull: true, TownFull: true, Protect: 5);
        player.EnterCopy(entry.Item1, entry.Item2);
        if (player.WarpTo is null) world.RemovePlace(player.Player.Id); // the warp was refused: he stays
    }

    /// <summary>The wars in memory (tests)</summary>
    internal IReadOnlyList<War> Wars => _book.Wars;

    /// <summary>The war of the two guilds, named in either order</summary>
    internal War? Between(string first, string second) => _book.Wars.Find(w =>
        string.Equals(w.NameA, first, StringComparison.OrdinalIgnoreCase) && string.Equals(w.NameB, second, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(w.NameA, second, StringComparison.OrdinalIgnoreCase) && string.Equals(w.NameB, first, StringComparison.OrdinalIgnoreCase));

    /// <summary>A running war ends as a draw, by the clock's usual way. On the tick</summary>
    internal bool StopByStaff(War war)
    {
        if (war.Status != GuildWarStatus.OnWar || war.Over || war.Busy) return false;
        (war.Outcome, war.Over) = (0, true);
        _book.PublishRunning();
        return true;
    }

    /// <summary>A war that is not over is dropped, with no result. On the tick</summary>
    internal bool CancelByStaff(War war) => _clock.Cancel(war);

    /// <summary>How many wars are in memory (tests)</summary>
    internal int WarCount => _book.Wars.Count;

    /// <summary>A war is being written or sent right now (tests wait for it)</summary>
    internal bool Working => _book.Wars.Exists(w => w.Busy);

    public void Dispose()
    {
        _book.Dispose();
    }

    private void OnTheTick(Action work)
    {
        if (_simulation is { } sim && !sim.IsCurrent) sim.Posted.Enqueue(work);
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
                if (_book.Loaded || ++sinceTry < LoadRetrySeconds) continue;
                sinceTry = 0;
                try
                {
                    await LoadWarsAsync(token);
                }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    if (_logger.IsEnabled(LogLevel.Warning)) _logger.LogWarning(e, "The guild wars could not be read yet");
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    /// <summary>The flags of the flag wars, looked at every half second</summary>
    private async Task FlagLoopAsync(CancellationToken token)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(500), _time);
        try
        {
            while (await timer.WaitForNextTickAsync(token)) OnTheTick(_flags.Step);
        }
        catch (OperationCanceledException)
        {
        }
    }

    /// <summary>A carrier of a flag died or leaves the world</summary>
    internal void DropFlag(PlayerEntity carrier) => _flags.Drop(carrier);

    // ---- the hit rule ---------------------------------------------------------------------------------------

    /// <summary>The guilds this one fights a running war with (the party finder hides the listings of a boss from them)</summary>
    internal IReadOnlyList<uint> EnemiesOf(uint guild)
    {
        var pairs = _book.Running;
        if (pairs.Length == 0) return [];
        var now = _book.Now.Ticks;
        List<uint>? enemies = null;
        foreach (var (x, y, ends) in pairs)
        {
            if (now < ends && (x == guild || y == guild)) (enemies ??= []).Add(x == guild ? y : x);
        }

        return enemies ?? [];
    }

    public bool AreEnemies(IPlayerEntity a, IPlayerEntity b)
    {
        var pairs = _book.Running;
        if (pairs.Length == 0) return false;
        if (a.Player.GuildId is not { } ga || b.Player.GuildId is not { } gb || ga == gb) return false;
        var now = _book.Now.Ticks;
        foreach (var (x, y, ends) in pairs)
        {
            if (now < ends && ((x == ga && y == gb) || (x == gb && y == ga))) return true; // never after EndsAt
        }

        return false;
    }

    public bool InWar(IPlayerEntity player)
    {
        ArgumentNullException.ThrowIfNull(player);
        var pairs = _book.Running;
        if (pairs.Length == 0 || player.Player.GuildId is not { } guild) return false;
        var now = _book.Now.Ticks;
        foreach (var (x, y, ends) in pairs)
        {
            if (now < ends && (x == guild || y == guild)) return true;
        }

        return false;
    }

    public bool Killed(IPlayerEntity killer, IPlayerEntity victim) => AreEnemies(killer, victim) && _score.Killed(killer, victim);

    public RestartRule Restart(RestartRule rule)
    {
        var wait = TimeSpan.FromSeconds(_book.Options.WarRestartSeconds);
        if (wait > TimeSpan.Zero) rule = rule with { HereWait = wait, TownWait = wait };
        rule = rule with { HereFull = _book.Options.WarRestartFull };
        return _book.Options.WarRestartHere ? rule : rule with { HereAllowed = false };
    }

    // ---- the other cores ----------------------------------------------------------------------------------------

    /// <summary>What another core did, on the tick</summary>
    internal void Apply(Message m)
    {
        if (m.OwnerCore == _book.Id) return;
        var war = _book.Wars.Find(w => w.Id == m.WarId);
        switch (m.Kind)
        {
            case MessageKind.Gone:
                ApplyGone(m.Guild, m.Name);
                return;
            case MessageKind.Declared when war is null:
                war = new War(new StoredWar(m.WarId, m.A, m.B, m.NameA, m.NameB, m.DeclaredBy, m.Type, GuildWarStatus.Declared,
                    m.ExpiresAt, null, null, null, 0, 0, m.OwnerA, m.OwnerB));
                _book.Wars.Add(war);
                _book.NoteDeclared(war);
                return;
            case MessageKind.Started: // believed only if the database says the war runs
                _ = ApplyStartedMessageAsync(m);
                return;
        }

        if (war is null) return;
        switch (m.Kind)
        {
            case MessageKind.Accepted: _book.ApplyAccepted(war, m.StartsAt, m.EndsAt); break;
            case MessageKind.Refused: _book.ApplyRefused(war, m.Guild); break;
            case MessageKind.Expired: _book.ApplyDropped(war, Texts.War.Expired, false); break;
            case MessageKind.Cancelled: _book.ApplyDropped(war, Texts.War.Cancelled, false); break;
            case MessageKind.Point: _score.ApplyPoint(war, m.Guild, m.Points, m.NewKill); break;
            case MessageKind.Ended: _score.ApplyEnded(war, m); break;
        }
    }

    /// <summary>
    /// A <c>Started</c> from the cache: the war starts here only when the row says it runs; a war this core never heard of is built from the row, not from the message
    /// </summary>
    private async Task ApplyStartedMessageAsync(Message m)
    {
        try
        {
            var row = await _book.Store.GetAsync(m.WarId, _book.Stop);
            if (row is not { Status: GuildWarStatus.OnWar }) return;
            var war = _book.Wars.Find(w => w.Id == m.WarId);
            if (war is null)
            {
                war = new War(row with { Status = GuildWarStatus.Waiting });
                _book.Wars.Add(war);
            }

            _book.ApplyStarted(war);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "A started guild war from the cache could not be checked (war {WarId})", m.WarId);
        }
    }

    private void ApplyGone(uint guild, string name)
    {
        foreach (var war in _book.Wars.Where(w => w.Has(guild)).ToArray())
        {
            _book.Remove(war);
            if (war.Status == GuildWarStatus.Declared) continue;
            foreach (var member in _book.MembersOf(war.Other(guild)))
            {
                member.SendText(Texts.War.Gone, name);
                GuildWarBook.Tell(member, war, GuildWarPhase.End);
            }

            if (war.Status == GuildWarStatus.OnWar) GuildWarBook.SendList(_world.GetPlayers(), [(war.A, war.B)], end: true);
        }

        _book.PublishRunning();
    }

    /// <summary>A guild was deleted (its rows are gone with it): the war ends with no result and the other guild is told, here and on the other cores</summary>
    public void GuildGone(uint guild, string name)
    {
        ApplyGone(guild, name);
        _book.Announce(new Message { OwnerCore = _book.Id, Kind = MessageKind.Gone, Guild = guild, Name = name });
    }

    /// <summary>A player who enters the world: the running wars, and the state of the player's own guild's war</summary>
    public void Enter(IPlayerEntity player)
    {
        GuildWarBook.SendList([player], _book.Running.Select(x => (x.A, x.B)), end: false);
        if (player is PlayerEntity { WarWatching: true, CopyPlace.Map: var watched } watcher) CameToWatch(watcher, watched);
        if (player.Player.GuildId is not { } mine) return;
        foreach (var war in _book.Wars.Where(w => w.Open && w.Has(mine)))
        {
            GuildWarBook.Tell(player, war, war.Status == GuildWarStatus.OnWar ? GuildWarPhase.OnWar : GuildWarPhase.WaitStart);
            if (war.Status != GuildWarStatus.OnWar) continue;
            player.Connection.Send(new GuildWarPoint { Gaining = mine, Other = war.Other(mine), Points = war.ScoreOf(mine) });
            player.Connection.Send(new GuildWarPoint { Gaining = war.Other(mine), Other = mine, Points = war.ScoreOf(war.Other(mine)) });
            if (player is PlayerEntity { WarWatching: false, CopyPlace.Map: var map } arrived && ReferenceEquals(map, war.Copy)) CameOntoMap(war, arrived, mine);
        }
    }

    // the one who comes in is always told; the others only when a number changed
    private static void CameOntoMap(War war, PlayerEntity arrived, uint guild)
    {
        var changed = (guild == war.A ? war.CameA : war.CameB).Add(arrived.Player.Id);
        SayNumbers(war, arrived, changed);
    }

    // one who watches is told the war's state and both scores, and counts as a watcher, not as one of a side. A member of a side has both as a
    // member (Enter): a second notice would be a second, mirrored war for his client
    private void CameToWatch(PlayerEntity watcher, World.Map copy)
    {
        watcher.SendChatCommand(WarMapCounts.Watching); // before the state and the numbers
        if (_book.Wars.Find(w => w.Copy == copy) is not { Status: GuildWarStatus.OnWar } war) return;
        watcher.Connection.Send(new GuildName { Id = war.A, Name = war.NameA });
        watcher.Connection.Send(new GuildName { Id = war.B, Name = war.NameB });
        if (watcher.Player.GuildId is not { } mine || !war.Has(mine))
        {
            watcher.Connection.Send(new GuildWarState { Guild = war.A, Enemy = war.B, Type = war.Type, Phase = GuildWarPhase.OnWar });
            watcher.Connection.Send(new GuildWarPoint { Gaining = war.A, Other = war.B, Points = war.ScoreA });
            watcher.Connection.Send(new GuildWarPoint { Gaining = war.B, Other = war.A, Points = war.ScoreB });
        }

        SayNumbers(war, watcher, changed: true);
    }

    /// <summary>One who watched leaves the world: the others on the map hear the new number of watchers</summary>
    internal void WatcherLeft(PlayerEntity watcher)
    {
        if (_book.Wars.Find(w => w.Copy is not null && w.Copy == watcher.SpawnedOn) is { } war) SayNumbers(war, watcher, changed: true, gone: true);
    }

    // the watchers are those on the map now who watch: a hidden member of the staff is not one, so the number tells nothing of him
    private static void SayNumbers(War war, PlayerEntity who, bool changed, bool gone = false)
    {
        var others = war.Copy!.Entities.OfType<PlayerEntity>().Where(x => x.Player.Id != who.Player.Id).ToList(); // one of an earlier visit who is on his way out is no longer him
        var count = others.Count(x => x.WarWatching) + (who.WarWatching && !gone ? 1 : 0);
        var watchers = WarMapCounts.Watchers(count);
        var sides = WarMapCounts.Sides(war.A, war.CameA.Count, war.B, war.CameB.Count, count);
        if (!gone) Say(who);
        if (changed) others.ForEach(Say);

        void Say(PlayerEntity to)
        {
            to.SendChatCommand(watchers);
            to.SendChatCommand(sides);
        }
    }

    /// <summary>For the staff: the war of the guild named, or else the one on whose copy <paramref name="map"/> is, when its copy is on this process</summary>
    internal War? WarToLookAt(IMap? map, string? guild) => _book.Wars.Find(w => w.Copy is not null && (string.IsNullOrEmpty(guild)
        ? w.Copy == map
        : string.Equals(w.NameA, guild, StringComparison.OrdinalIgnoreCase) || string.Equals(w.NameB, guild, StringComparison.OrdinalIgnoreCase)));

    // a short wait between two entries of one character (docs/design/guilds/guild-war-maps.md, section 6)
    private static readonly TimeSpan WatchAgain = TimeSpan.FromSeconds(10);
    private readonly Dictionary<uint, DateTime> _watchAgainAt = [];

    /// <summary>The arena and flag wars that have started and can be watched here: their copy is on this process</summary>
    internal List<War> Watchable() => _book.Wars.Where(w => w is { Status: GuildWarStatus.OnWar, Over: false, Copy.Closing: false }).ToList();

    /// <summary>To watch a war from the Battle Bailiff: onto the war's copy, unseen, and back here when he leaves. On the tick</summary>
    internal void Watch(PlayerEntity player, uint warId)
    {
        if (_book.Wars.Find(w => w.Id == warId) is not { Status: GuildWarStatus.OnWar, Over: false, Copy: { Closing: false } copy } war || _world is not World.World world)
        {
            player.SendText(Texts.War.JoinClosed);
            return;
        }

        if (player.InDuel)
        {
            player.SendText(Texts.Refusal.Duel);
            return;
        }

        if (player.WhyNot(Activity.Dungeon) is { } why)
        {
            if (why.Text is { } text) player.SendText(text);
            return;
        }

        if (player.FightSecondsLeft is > 0 and var fight)
        {
            player.SendText(Texts.Travel.InAFight, fight);
            return;
        }

        if (world.WatcherPlaces(copy) >= _book.Options.WarMaxWatchers)
        {
            player.SendText(Texts.War.WatchFull);
            return;
        }

        if (_watchAgainAt.TryGetValue(player.Player.Id, out var again) && again > _book.Now)
        {
            player.SendText(Texts.War.WatchWait);
            return;
        }

        // the watchers' place, in metres of the map (docs/design/guilds/guild-war-maps.md)
        var (mx, my) = war.Type == War.FlagType ? (122, 131) : (141, 117);
        var entry = ((int)copy.Position.X + mx * 100, (int)copy.Position.Y + my * 100);
        if (world.Enter(player.Player.Id, copy, entry, (player.PositionX, player.PositionY)) is not { } place)
        {
            player.SendText(Texts.War.JoinClosed);
            return;
        }

        place.Watching = true;
        player.LeaveHisParty();
        player.EndGuildEffects(); // he takes no part
        player.EnterCopy(entry.Item1, entry.Item2);
        if (player.WarpTo is null) world.RemovePlace(player.Player.Id); // the warp was refused: he stays
        else _watchAgainAt[player.Player.Id] = _book.Now + WatchAgain;
    }

    // ---- what the parts do ------------------------------------------------------------------------------------

    /// <inheritdoc cref="GuildWarDeclarations.DeclareAsync"/>
    public Task DeclareAsync(IPlayerEntity leader, string targetName, int type) => _declarations.DeclareAsync(leader, targetName, type);

    /// <inheritdoc cref="GuildWarDeclarations.AcceptAsync"/>
    public Task AcceptAsync(IPlayerEntity leader, string name) => _declarations.AcceptAsync(leader, name);

    /// <inheritdoc cref="GuildWarDeclarations.RefuseAsync"/>
    public Task RefuseAsync(IPlayerEntity leader, string name) => _declarations.RefuseAsync(leader, name);

    /// <inheritdoc cref="GuildWarDeclarations.HasDeclarationFor"/>
    public bool HasDeclarationFor(IPlayerEntity leader, string name) => _declarations.HasDeclarationFor(leader, name);

    /// <inheritdoc cref="GuildWarBook.IsAtWar"/>
    internal bool IsAtWar(uint guild) => _book.IsAtWar(guild);

    /// <inheritdoc cref="GuildWarClock.Advance"/>
    internal void Advance()
    {
        _clock.Advance();
        foreach (var (player, until) in _watchAgainAt)
        {
            if (until <= _book.Now) _watchAgainAt.Remove(player); // a wait that is over is not kept
        }
    }

    /// <summary>The waits between two watches that are kept (tests)</summary>
    internal int WatchWaits => _watchAgainAt.Count;
}
