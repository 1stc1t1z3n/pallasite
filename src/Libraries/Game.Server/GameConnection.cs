using System.Net.Sockets;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Pallasite.API;
using Pallasite.API.Core.Timekeeping;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.World;
using Pallasite.API.Packets;
using Pallasite.API.Packets.Guild;
using Pallasite.API.Packets.QuickBar;
using Pallasite.API.Packets.Storage;
using Pallasite.Core.Packets;
using Pallasite.Caching;
using Pallasite.Core.Event;
using Pallasite.Core.Networking;
using Pallasite.Networking;
using Pallasite.Game.World;
using Pallasite.Game.World.Entities;
using Pallasite.Game.PacketHandlers.Game;

namespace Pallasite.Game;

public class GameConnection : Connection, IGameConnection, IKnowsNewerPackets
{
    private readonly IWorld _world;
    private readonly ILogger<GameConnection> _log;
    private readonly ICacheManager _cacheManager;
    private readonly EventSystem _events;
    private readonly Lock _pingLock = new();
    private long _pingEventId = -1;
    private bool _closed;
    private readonly double _droppedPacketScore;
    private readonly SimulationThread? _simulation;
    private readonly Marks.MarkService? _marks;
    private bool _unsent; // in SimulationThread.Unsent; tick thread only
    public IServerBase Server { get; }
    public Guid? AccountId { get; set; }
    public string Username { get; set; } = "";
    public IPlayerEntity? Player { get; set; }
    public string Locale { get; set; } = "pt";
    public uint SessionKey { get; set; }
    public bool WarpPending { get; set; }

    /// <summary>
    /// The connection sent a packet of the headers 0xE0 to 0xEF (today the party finder's): it knows the packets of this server, and only then is it sent
    /// one (the original client never is). Also what <see cref="AttackBroadcastMode.NewerClients"/> asks for.
    /// </summary>
    internal bool KnowsNewerPackets { get; set; }

    bool IKnowsNewerPackets.KnowsNewerPackets => KnowsNewerPackets;

    /// <summary>A packet that is not valid counts on the abuse counter of the connection, as a dropped packet does (S2-35)</summary>
    internal void CountInvalidPacket() => OnPacketDropped(null);

    /// <summary>The login of this session closed the one that was in the game: the player is told once it entered</summary>
    internal bool ReplacedSession { get; set; }

    /// <summary>The key of this login was issued by a warp: for which character, and whether he rode. Read once, at EnterGame</summary>
    internal (uint Character, bool Riding, bool Invisible, long? Loss)? WarpArrival { get; set; }

    private Channels.ChannelState? _counted;

    /// <summary>The login was accepted: this connection counts in the channel until it ends</summary>
    internal void CountIn(Channels.ChannelState channel, Channels.ChannelState.Seat seat)
    {
        if (Interlocked.CompareExchange(ref _counted, channel, null) is not null) return; // the seat goes back when it is disposed
        seat.Keep();
    }

    /// <summary>The player asked to leave (<c>/quit</c>, <c>/logout</c>): its place is not kept for a return</summary>
    internal bool LeftOnPurpose { get; set; }


    public GameConnection(IServerBase server, TcpClient client, ILogger<GameConnection> logger,
        IWorld world,
        [FromKeyedServices(HostingOptions.MODE_GAME)]
        IPacketReader packetReader,
        ICacheManager cacheManager, EventSystem events, IOptionsMonitor<HostingOptions> hosting,
        IServiceProvider? services = null)
        : base(logger, packetReader,
            (hosting ?? throw new ArgumentNullException(nameof(hosting))).Get(HostingOptions.MODE_GAME))
    {
        _world = world;
        _log = logger;
        Server = server;
        _cacheManager = cacheManager;
        _events = events;
        _simulation = services?.GetService<SimulationThread>();
        _marks = services?.GetService<Marks.MarkService>();
        var dropsToKick = hosting.Get(HostingOptions.MODE_GAME).PacketLimits.DroppedToKick;
        _droppedPacketScore = dropsToKick > 0 ? MovementValidator.DisconnectScore / dropsToKick : 0;
        Init(client);
    }

    protected override bool FlushesWithTheTick()
    {
        if (_simulation?.IsCurrent != true) return false; // the login, the ping of a stopped tick: at once
        if (!_unsent)
        {
            _unsent = true;
            _simulation.Unsent.Add(this);
        }

        return true;
    }

    /// <summary>The end of a tick that sent something here (<see cref="SimulationThread.SendUnsent"/>)</summary>
    internal void SendTick()
    {
        _unsent = false;
        FlushTick();
    }

    protected override Func<bool>? LargePackets => () => Mark is not null;

    protected override bool LoggedIn => AccountId is not null || Mark is not null;

    /// <summary>The guild mark connection: the session whose pair opened it. It has no account or player of its own and takes only the mark packets</summary>
    internal (Guid Account, uint SessionKey)? Mark { get; private set; }

    /// <summary>The pair this login's character list carries</summary>
    internal (uint Handle, uint Key) MarkPair { get; set; }

    private int _holdsMarkPlace;

    private void ReleaseMarkPlace()
    {
        if (Interlocked.Exchange(ref _holdsMarkPlace, 0) == 1 && Mark is var (account, _)) _marks?.Release(account);
    }

    // before the socket closes: a client that sees the close and opens again at once finds the place free
    protected override void OnClosing() => ReleaseMarkPlace();

    /// <summary>A right pair stood in place of the handshake reply: the connection goes on as one does before a login</summary>
    internal void BecomeMark(Guid account, uint sessionKey)
    {
        Mark = (account, sessionKey);
        Interlocked.Exchange(ref _holdsMarkPlace, 1);
        if (IsClosed) ReleaseMarkPlace(); // closed while the pair was looked up: the close found nothing to give back
        SkipClockSync();
    }

    protected override bool IsPong(object packet) => packet is Pong;

    protected override void OnHandshakeFinished()
    {
        Server.CallConnectionListener(this);
        var pingInterval = TimeSpan.FromSeconds(NetworkingConstants.PingIntervalInSeconds);
        var ping = new Ping();
        lock (_pingLock)
        {
            // the connection may close on another thread while the handshake finishes: never schedule after that
            if (_closed) return;
            _pingEventId = _events.EnqueueEvent(() =>
            {
                Send(ping);
                if (Mark is var (account, sessionKey) && _marks is { } marks) CloseWhenSessionEnds(marks, account, sessionKey);
                return pingInterval;
            }, pingInterval, retryAfter: pingInterval);
        }
    }

    /// <summary>A mark connection ends with its login's session: looked at with each ping, off the tick</summary>
    private void CloseWhenSessionEnds(Marks.MarkService marks, Guid account, uint sessionKey) =>
        GameEventManager.RunWithoutWaiting(Task.Run(async () =>
        {
            if (!await marks.AliveAsync(account, sessionKey)) Close();
        }), _log);

    private void StopPing()
    {
        lock (_pingLock)
        {
            _closed = true;
            if (_pingEventId >= 0) _events.CancelEvent(_pingEventId);
            _pingEventId = -1;
        }
    }

    protected override async Task OnCloseAsync(bool expected = true)
    {
        // before any await: Close() does not wait for this method, and the ping must stop with the connection
        StopPing();

        // an EnterGame that runs after the close must not put this player in the world
        if (Player is PlayerEntity leaving) leaving.LeftTheGame = true;

        // Runs once per connection (Connection.Close is idempotent), for every way a connection ends: a lost
        // connection, a handler's Close() (anti-cheat, bad phase), a command and the server shutdown. So it saves
        // the player itself, whatever `expected` says: before, a handler's Close() only took the player out of the
        // world, and the save came from the second Close of the read loop, racing with the tick.
        // Each step on its own: a cache or database that fails at one of them never skips the ones after it.
        if (Player is { } player)
        {
            // The one way out of the game: when a command, a kick or a warp began it, this waits for that same one; a
            // player not in the world has nothing to save
            try
            {
                await _world.DespawnPlayerAsync(player);
            }
            catch (Exception e)
            {
                _log.LogError(e, "Closing the connection of {Name}: the logout save failed", player.Name);
            }

            // a pair unit he is in ends first (and what a refused one writes back): his session ends after it, so no login reads him before
            if (player is PlayerEntity inUnit) await StepAsync("waiting for a pair unit", inUnit.WaitForPairUnitsAsync);

            // The Server store only: player:{id} (CachePlayerRepository, the write-behind queue) is this core's
            // cache, and the Shared store never holds it. What Shared holds for the player is the account session,
            // which EndSessionAsync below ends, or on a warp keeps for 30 s so the destination core can take it over.
            // One key: a DEL, not a SCAN of the whole database on every logout.
            await StepAsync("dropping the cached player",
                async () => await _cacheManager.Server.DelAsync($"player:{player.Player.Id}"));

            // a warp this close ran into ends first: whether the client got the Warp decides how the session ends
#pragma warning disable VSTHRD003 // it needs the tick, never this close
            if (player is PlayerEntity { Warping: { } warping }) await warping;
#pragma warning restore VSTHRD003

            // Only the map frees a player that was in the world. One that never was (the connection closed while
            // loading, or the entry was refused) is freed here: its scope, its place in the queue's sessions and its
            // subscriptions. Nothing to save: the despawn above left it as the database has it. Once: Dispose is idempotent.
            if (player is PlayerEntity { SpawnedOn: null } unplaced) unplaced.Dispose();
        }

        await StepAsync("ending the session", EndSessionAsync);

        _counted?.Remove(AccountId, handedOver: WarpPending, onPurpose: LeftOnPurpose);
        Server.RemoveConnection(this);
    }

    private async Task StepAsync(string what, Func<Task> step)
    {
        try
        {
            await step();
        }
        catch (Exception e)
        {
            _log.LogError(e, "Closing connection {Id}: {Step} failed", Id, what);
        }
    }

    /// <summary>
    /// Ends the session in any phase. The token was consumed by TokenLogin (a warp reissued it before sending the
    /// Warp, see <see cref="SessionKeys"/>). Without a warp the account key goes, so auth accepts a new login.
    /// </summary>
    private async Task EndSessionAsync()
    {
        if (AccountId is not { } accountId || SessionKey == 0)
        {
            return;
        }

        // Compare and act in one step: the key may have expired and been issued again for a new login (another
        // session), and deleting that one let a third login in with the second still in the game: a dupe
        var accountTokenKey = $"account:token:{accountId}";
        var selectedPlayerKey = $"account:{accountId}:game:select:selected-player";
        if (WarpPending)
        {
            // The destination core may already own the session with this same key: never recreate token:{key}
            // here (a second connection could take it), only make sure nothing outlives a missed reconnect.
            if (await _cacheManager.Shared.ExpireIfEqualsAsync(accountTokenKey, SessionKey, ExpiresIn.ThirtySeconds) == 1)
            {
                await _cacheManager.Server.ExpireAsync(selectedPlayerKey, ExpiresIn.ThirtySeconds);
            }
        }
        else if (await _cacheManager.Shared.DelIfEqualsAsync(accountTokenKey, SessionKey) == 1)
        {
            await _cacheManager.Server.DelAsync(selectedPlayerKey);
            await _cacheManager.Shared.DelIfEqualsAsync(SessionManager.OwnerKey(accountId),
                SessionManager.Owner(Server, SessionKey));
        }
    }

    protected override async Task OnReceiveAsync(IPacketSerializable packet)
    {
        if (Mark is not null && packet is not (Pong or MarkIndexRequest or MarkSheetRequest or MarkUpload
                or GuildSymbolUpload or GuildSymbolRequest))
        {
            Close();
            return;
        }

        // after a Warp this connection only answers pings: the session continues on the connection that reconnects
        if (WarpPending && packet is not Pong) return;
        // and once a warp began the packets of this player change nothing any more: it is saved for the destination
        if (Player is PlayerEntity { WarpTo: not null } && packet is not Pong) return;

        // a staff member who watches: what is not on the list is refused here, also a packet added later. Read off the tick (volatile): his own
        // command changes it, and a lost permission, which may come while a packet is on its way
        if (Phase == EPhase.GAME && Player is PlayerEntity { Invisible: true } watcher && !PassesWhileWatching(packet, watcher.WarWatching))
        {
            await watcher.RunOnTheTickAsync(() =>
            {
                watcher.RefuseWatching();
                return Task.CompletedTask;
            });
            return;
        }

        // S1-60 (ADR-001): movement and combat go to the player's inbox for the tick (TickPacketHandlers). The other
        // packets run on the tick too (step 3), after the tick ran the ones before them, so the order of the
        // connection holds; their awaits (database, cache) let the tick go meanwhile
        if (Player is PlayerEntity player && player.QueuesForTheTick)
        {
            if (Phase == EPhase.GAME && TickPacketHandlers.RunsOnTheTick(packet))
            {
                if (!player.QueueForTheTick(new PlayerInbox.Item(packet, 0, 0)))
                {
                    _log.LogWarning("Closing the connection of {Name}: {Capacity} packets waiting for the tick",
                        player.Name, PlayerInbox.Capacity);
                    Close();
                }

                return;
            }

            if (!await player.Inbox.WaitUntilEmptyAsync())
            {
                _log.LogWarning("The tick did not run the packets of {Name} within {Timeout}", player.Name,
                    PlayerInbox.EmptyTimeout);
            }

            // checked again on the tick, where a warp begins. The warp waits for this handler before it saves
            await player.RunOnTheTickAsync(() => player.WarpTo is not null && packet is not Pong
                ? Task.CompletedTask
                : player.RunHandlerAsync(packet.GetType().Name, Server.CallListenerAsync(this, packet))); // counted on the turn that starts it
            return;
        }

        await Server.CallListenerAsync(this, packet);
    }

    /// <summary>
    /// The packets of a staff member who watches (docs/design/world/visibility.md): he looks, walks, whispers, types commands and uses his storage and
    /// inventory windows. The player commands of the chat are refused after this, where the command is read
    /// </summary>
    internal static bool PassesWhileWatching(IPacketSerializable packet, bool war = false) => packet switch
    {
        // one who watches a war talks to the others who watch it, and handles no item and no storage
        ChatIncoming chat when war => chat.MessageType is ChatMessageType.NORMAL or ChatMessageType.SHOUT,
        ItemMove or SafeboxCheckin or SafeboxCheckout or SafeboxItemMove or MallCheckout when war => false,
        ChatIncoming chat => chat.MessageType == ChatMessageType.NORMAL && chat.Message.StartsWith('/'),
        Pong or GcHandshake or API.Packets.Version or HackCheck => true,
        CharacterMove or CharacterPosition => true,
        TargetChange or TargetInfoLoad or WhisperIncoming => true,
        ItemMove or QuickBarAdd or QuickBarRemove or QuickBarSwap => true,
        SafeboxCheckin or SafeboxCheckout or SafeboxItemMove or MallCheckout => true,
        _ => false
    };

    /// <summary>S2-35: in game, a dropped packet counts on the abuse counter of the corrections and refused attacks</summary>
    protected override void OnPacketDropped(byte? header)
    {
        if (_droppedPacketScore > 0 && Player is PlayerEntity player) player.AddDroppedPacketAbuse(_droppedPacketScore);
    }

    protected override ServerClock GetClock()
    {
        return Server.Clock;
    }
}