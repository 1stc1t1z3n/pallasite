using Pallasite.API.Packets.Market;
using Pallasite.API.Packets.Quest;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Players;
using Pallasite.API.Packets;
using Pallasite.API.Packets.Finder;
using Pallasite.Auth.Packets;
using Pallasite.Core.Packets;
using Pallasite.Networking;
using Pallasite.Networking.Cipher;

namespace Pallasite.HeadlessClient;

/// <summary>
/// A bot that speaks the protocol of our server like the real client: auth login, token login on the game
/// server, character create/select and entering the game. See docs/project/HEADLESS-TESTS.md.
/// </summary>
public sealed class HeadlessClient : IAsyncDisposable
{
    /// <summary>Game port of <c>Executables/Single</c>, used when no game endpoint is given</summary>
    public const int DefaultGamePort = 13001;

    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(10);

    /// <summary>Key of the reader for what the auth server sends</summary>
    internal const string MODE_AUTH = "auth";

    /// <summary>Key of the reader for what the game server sends</summary>
    internal const string MODE_GAME = "game";

    // Same packets and reader as the server (Pallasite.Protocol), with the direction flipped
    private static readonly ServiceProvider PacketServices = new ServiceCollection()
        .AddLogging()
        .AddSingleton<IConfiguration>(new ConfigurationBuilder().Build())
        .AddKeyedSingleton<IPacketManager>(MODE_AUTH, (provider, _) => new PacketManager(
            provider.GetRequiredService<ILogger<PacketManager>>(), ProtocolPackets.Auth(EDirection.OUTGOING)))
        .AddKeyedSingleton<IPacketManager>(MODE_GAME, (provider, _) => new PacketManager(
            provider.GetRequiredService<ILogger<PacketManager>>(), ProtocolPackets.Game(EDirection.OUTGOING)))
        .AddKeyedSingleton<IPacketReader, PacketReader>(MODE_AUTH)
        .AddKeyedSingleton<IPacketReader, PacketReader>(MODE_GAME)
        .BuildServiceProvider();

    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly Queue<PacketLogEntry> _log = new();
    private int _logLimit = 100_000;
    private uint? _own;
    private (int X, int Y)? _position;
    private int _timesTold;
    private readonly TimeSpan _timeout;
    private PacketConnection? _game;
    private IPEndPoint? _gameEndpoint;
    private uint _token;
    private uint[] _xteaKey = [];
    private byte _slot;
    private CipherClientOptions? _cipherOptions;
    private int _syncs;
    private TimeSpan? _lastAttack;
    private bool _attackUnconfirmed; // a hit sent without a reply (SendAsync): SyncAsync confirms it

    /// <summary>
    /// Least time between two <see cref="Attack"/> packets, as a player at a combo's pace: the server refuses hits
    /// faster than its limit (S2-04, 294 ms bare-handed at the default attack speed). Zero sends them at once.
    /// Counted from when the bot knows the server ran the last hit (its <see cref="DamageInfo"/>, or a
    /// <see cref="SyncAsync"/>), not from when it sent it: the server times each hit when the tick runs it, and a
    /// hit that waited longer for the tick than the next one left less than this between them (the first hit of a
    /// process, while it compiles the combat code: 285 ms of 400, 1 run in 30).
    /// </summary>
    public TimeSpan AttackInterval { get; set; } = TimeSpan.FromMilliseconds(400);

    public string Username { get; }

    /// <summary>Character list as the game server sent it after the token login</summary>
    public Characters Characters { get; private set; } = new();

    /// <summary>Empire the game server sent after the token login</summary>
    public EEmpire AccountEmpire { get; private set; }

    /// <summary>The most entries <see cref="PacketLog"/> keeps: the oldest are dropped. A bot that runs for hours sets it low</summary>
    public int PacketLogLimit
    {
        get => _logLimit;
        set
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(value);
            lock (_log)
            {
                _logLimit = value;
                TrimLog();
            }
        }
    }

    /// <summary>The packets sent and received on the auth and game connections, in order, the last <see cref="PacketLogLimit"/></summary>
    public IReadOnlyList<PacketLogEntry> PacketLog
    {
        get
        {
            lock (_log)
            {
                return _log.ToArray();
            }
        }
    }

    /// <summary>
    /// Where the server last told this client it stands: the character details of the selection, or the character shown again with its own
    /// id (what a put back, a restart or a way into a copy sends). The client has nothing else to go by, and the next steps it walks start here.
    /// Null before the selection
    /// </summary>
    public (int X, int Y)? Position
    {
        get
        {
            lock (_log)
            {
                return _position;
            }
        }
    }

    // kept as the packets come, not read from the log: the log forgets
    private void Told(object packet)
    {
        if (packet is CharacterDetails details) (_own, _position) = (details.Vid, (details.PositionX, details.PositionY));
        else if (packet is SpawnCharacter spawn && spawn.Vid == _own) _position = (spawn.PositionX, spawn.PositionY);
        else return;
        _timesTold++;
    }

    /// <summary>
    /// Walks <paramref name="steps"/> short steps east from <see cref="Position"/>, as a client does after it was put somewhere: each report is a
    /// step of <paramref name="step"/> units from the last, paced as a walk (a step every 250 ms). Waits for the server to have run them.
    /// Returns false if the server put the character back (it told the client its own position again). Synced first: what the server sent
    /// before (the own character shown after the entry's game phase) is read before the count, not taken for a put back
    /// </summary>
    public async Task<bool> WalkAsync(int steps = 4, int step = 100, CancellationToken cancellationToken = default)
    {
        await SyncAsync(cancellationToken);
        var (x, y) = Position ?? throw new InvalidOperationException("The server never told this client where it stands");
        var before = Volatile.Read(ref _timesTold);
        for (var i = 1; i <= steps; i++)
        {
            await MoveToAsync(x + i * step, y, cancellationToken);
            await Task.Delay(250, cancellationToken);
        }

        await SyncAsync(cancellationToken);
        return Volatile.Read(ref _timesTold) == before;
    }

    /// <summary>False: the game connection stops answering the server's Ping (a client that keeps sending but never
    /// answers, S1-138)</summary>
    public bool AnswerPings
    {
        get => Game.AnswerPings;
        set => Game.AnswerPings = value;
    }

    /// <summary>This client's own clock: a test sets it apart from the server's</summary>
    public TimeProvider Clock { get; set; } = TimeProvider.System;

    private TimeSpan _serverAhead;

    /// <summary>The server's time as this client has it: its own clock, set by the last <see cref="GameTime"/></summary>
    public DateTimeOffset ServerNow => Clock.GetUtcNow() + _serverAhead;

    private PacketConnection Game => _game ?? throw new InvalidOperationException("Not connected to the game");

    internal HeadlessClient(string username, TimeSpan timeout)
    {
        Username = username;
        _timeout = timeout;
    }

    /// <summary>
    /// Logs in on the auth server, connects to the game server with the token and waits for the character list.
    /// </summary>
    /// <param name="auth">Auth server endpoint</param>
    /// <param name="game">Game server endpoint; defaults to the auth address with <see cref="DefaultGamePort"/></param>
    /// <param name="username">Test account</param>
    /// <param name="password">Test account password (never logged)</param>
    /// <param name="timeout">Timeout for each step; defaults to <see cref="DefaultTimeout"/></param>
    /// <param name="clientVersion">Sent before the login, as a client of ours does (S2-26); null logs in as an
    /// original client, which sends none</param>
    /// <param name="cancellationToken"></param>
    public static Task<HeadlessClient> ConnectAsync(IPEndPoint auth, IPEndPoint? game, string username,
        string password, TimeSpan? timeout = null, System.Version? clientVersion = null,
        CancellationToken cancellationToken = default)
        => ConnectAsync(auth, game, username, password, null, timeout, clientVersion, cancellationToken);

    /// <summary>
    /// As <see cref="ConnectAsync(IPEndPoint, IPEndPoint?, string, string, TimeSpan?, System.Version?, CancellationToken)"/>,
    /// asking both servers for the cipher of ADR-005 (<paramref name="cipher"/>; null: in the clear). A server that closes
    /// during the negotiation is tried again a few times, waiting longer each time and by a random amount; a server whose
    /// signature or key is not the expected one is not.
    /// </summary>
    public static async Task<HeadlessClient> ConnectAsync(IPEndPoint auth, IPEndPoint? game, string username,
        string password, CipherClientOptions? cipher, TimeSpan? timeout = null, System.Version? clientVersion = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(auth);
        ArgumentNullException.ThrowIfNull(username);
        ArgumentNullException.ThrowIfNull(password);
        var client = new HeadlessClient(username, timeout ?? DefaultTimeout) { _cipherOptions = cipher };
        try
        {
            await client.LoginAsync(auth, game ?? new IPEndPoint(auth.Address, DefaultGamePort), password,
                clientVersion, cancellationToken);
            return client;
        }
        catch
        {
            await client.DisposeAsync();
            throw;
        }
    }

    private async Task LoginAsync(IPEndPoint authEndpoint, IPEndPoint gameEndpoint, string password,
        System.Version? clientVersion, CancellationToken cancellationToken)
    {
        // The client sends a 128-bit XTEA key with the login. Our server reads and ignores it: no traffic is
        // encrypted (see the PR of S0-04), so the key only fills the field like the real client does.
        var xteaKey = new uint[4];
        RandomNumberGenerator.Fill(MemoryMarshal.AsBytes(xteaKey.AsSpan()));

        uint token;
        await using (var auth = await ConnectAsync("auth", authEndpoint, MODE_AUTH, cancellationToken))
        {
            await auth.WaitForAsync<GcPhase>(p => p.Phase == EPhase.AUTH, _timeout, cancellationToken);
            if (clientVersion is not null)
            {
                await auth.SendAsync(new ClientVersion
                {
                    Major = (ushort)clientVersion.Major, Minor = (ushort)clientVersion.Minor,
                    Patch = (ushort)Math.Max(0, clientVersion.Build)
                }, cancellationToken);
            }

            await auth.SendAsync(new LoginRequest { Username = Username, Password = password, EncryptKey = xteaKey },
                cancellationToken);
            var reply = await auth.WaitForAsync<object>(p => p is LoginSuccess or LoginFailed,
                _timeout, cancellationToken);
            if (reply is LoginFailed failed)
            {
                // S2-26: the server sends the least version it takes before the LoginFailed, on the same connection
                var min = PacketLog.Where(e => e is { Sent: false, Connection: "auth" })
                    .Select(e => e.Packet).OfType<MinClientVersion>().LastOrDefault();
                var needs = min is null ? "" : $" (the server needs version {min.Major}.{min.Minor}.{min.Patch})";
                throw new InvalidOperationException($"Login of {Username} failed: {failed.Status}{needs}");
            }

            token = ((LoginSuccess)reply).Key;
        }

        (_gameEndpoint, _token, _xteaKey) = (gameEndpoint, token, xteaKey);
        _game = await ConnectAsync("game", gameEndpoint, MODE_GAME, cancellationToken);
        await _game.WaitForAsync<GcPhase>(p => p.Phase == EPhase.LOGIN, _timeout, cancellationToken);
        await _game.SendAsync(new TokenLogin { Username = Username, Key = token, Xteakeys = xteaKey },
            cancellationToken);
        var answer = await _game.WaitForAsync<object>(p => p is Empire or GameLoginFailed, _timeout, cancellationToken);
        if (answer is GameLoginFailed refused) throw new InvalidOperationException($"The game refused {Username}: {refused.Status}");
        AccountEmpire = ((Empire)answer).EmpireId;
        Characters = await _game.WaitForAsync<Characters>(null, _timeout, cancellationToken);
    }

    /// <summary>
    /// Selects the character called <paramref name="name"/>, creating it in the first free slot if the account
    /// does not have it. Returns once the server is in the loading phase.
    /// The first character of an account chooses its kingdom: <see cref="AccountEmpire"/>, or Shinsoo if it has none.
    /// </summary>
    public Task<Character> CreateOrSelectCharacterAsync(string name, EPlayerClassGendered playerClass,
        CancellationToken cancellationToken = default) =>
        CreateOrSelectCharacterAsync(name, playerClass, EEmpire.NEUTRAL, cancellationToken);

    /// <summary>
    /// The same, with the kingdom that the first character of the account chooses (<see cref="EEmpire.NEUTRAL"/>: no choice of
    /// the caller). An account that has characters keeps its kingdom, and none is sent.
    /// </summary>
    public async Task<Character> CreateOrSelectCharacterAsync(string name, EPlayerClassGendered playerClass, EEmpire kingdom,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(name);
        var list = Characters.CharacterList;
        var slot = Array.FindIndex(list, c => c.Id != 0 && c.Name == name);
        if (slot < 0)
        {
            slot = Array.FindIndex(list, c => c.Id == 0);
            if (slot < 0)
            {
                throw new InvalidOperationException($"Account {Username} has no free character slot");
            }

            if (list.All(c => c.Id == 0))
            {
                // like the empire selection screen of a new account (the server sends none until one was chosen)
                if (kingdom == EEmpire.NEUTRAL) kingdom = AccountEmpire == EEmpire.NEUTRAL ? EEmpire.SHINSOO : AccountEmpire;
                await Game.SendAsync(new Empire { EmpireId = kingdom }, cancellationToken);
            }

            await Game.SendAsync(new CreateCharacter { Slot = (byte)slot, Name = name, Class = playerClass },
                cancellationToken);
            var reply = await Game.WaitForAsync<object>(
                p => p is CreateCharacterSuccess or CreateCharacterFailure, _timeout, cancellationToken);
            if (reply is CreateCharacterFailure failure)
            {
                throw new InvalidOperationException($"Creating character {name} failed (error {failure.Error})");
            }

            var success = (CreateCharacterSuccess)reply;
            slot = success.Slot;
            list[slot] = success.Character;
        }

        _slot = (byte)slot;
        await Game.SendAsync(new SelectCharacter { Slot = (byte)slot }, cancellationToken);
        await Game.WaitForAsync<GcPhase>(p => p.Phase == EPhase.LOADING, _timeout, cancellationToken);
        return list[slot];
    }

    /// <summary>
    /// Waits for the <see cref="Warp"/> and answers it as the client does: it connects to the game server again with the key the login
    /// gave (the server issued it again before the Warp), takes the same character and enters the game. Returns the Warp.
    /// </summary>
    public async Task<Warp> FollowWarpAsync(CancellationToken cancellationToken = default) => await FollowWarpAsync(_timeout, cancellationToken);

    /// <summary>The same, waiting up to <paramref name="timeout"/> for the Warp: one that the server's clock sends (the end of a copy) is no race with the default wait</summary>
    public async Task<Warp> FollowWarpAsync(TimeSpan timeout, CancellationToken cancellationToken = default)
    {
        var warp = await WaitForAsync<Warp>(null, timeout, cancellationToken);
        _gameEndpoint = new IPEndPoint(new IPAddress(BitConverter.GetBytes(warp.ServerAddress)), warp.ServerPort); // maybe another core or channel
        await ReconnectAsync(cancellationToken);
        return warp;
    }

    /// <summary>The game connection is made again, as after a Warp: token login, the same character, the game</summary>
    public async Task ReconnectAsync(CancellationToken cancellationToken = default)
    {
        var endpoint = _gameEndpoint ?? throw new InvalidOperationException("Not logged in");
        if (_game is not null) await _game.DisposeAsync();
        _game = await ConnectAsync("game", endpoint, MODE_GAME, cancellationToken);
        await _game.WaitForAsync<GcPhase>(p => p.Phase == EPhase.LOGIN, _timeout, cancellationToken);
        await _game.SendAsync(new TokenLogin { Username = Username, Key = _token, Xteakeys = _xteaKey }, cancellationToken);
        await _game.WaitForAsync<Empire>(null, _timeout, cancellationToken);
        Characters = await _game.WaitForAsync<Characters>(null, _timeout, cancellationToken);
        await _game.SendAsync(new SelectCharacter { Slot = _slot }, cancellationToken);
        await _game.WaitForAsync<GcPhase>(p => p.Phase == EPhase.LOADING, _timeout, cancellationToken);
        await EnterGameAsync(cancellationToken);
    }

    /// <summary>
    /// Shows the server that this client knows the packets of the headers 0xE0 to 0xEF, as the first one of them does: a request of the party finder
    /// ("my party"); whether the finder is on or off. Needed to be sent what an original client is not (S2-36, the <c>AttackBroadcast</c>).
    /// </summary>
    public async Task AnnounceNewerClientAsync(CancellationToken cancellationToken = default)
    {
        await Game.SendAsync(new PartyFinderGet { Request = 1, Kind = FinderGetKind.MyParty }, cancellationToken);
        await SyncAsync(cancellationToken); // the server read it before the sync's chat line
    }

    /// <summary>Sends <see cref="EnterGame"/> and waits until the server is in the game phase</summary>
    public async Task EnterGameAsync(CancellationToken cancellationToken = default)
    {
        // asked for before the server can send it: in a crowded place more follows it than the inbox keeps
        var clock = Game.WaitForAsync<GameTime>(null, _timeout, cancellationToken);
        await Game.SendAsync(new EnterGame(), cancellationToken);
        await Game.WaitForAsync<GcPhase>(p => p.Phase == EPhase.GAME, _timeout, cancellationToken);
        var time = await clock;
        _serverAhead = DateTimeOffset.FromUnixTimeSeconds(time.Time) - Clock.GetUtcNow();
    }

    /// <summary>
    /// Starts walking to (<paramref name="x"/>, <paramref name="y"/>), like a click on the ground. The server
    /// does not answer the mover; nearby players get a <see cref="CharacterMoveOut"/>.
    /// </summary>
    public Task MoveToAsync(int x, int y, CancellationToken cancellationToken = default)
    {
        return Game.SendAsync(new CharacterMove
        {
            MovementType = CharacterMovementType.MOVE,
            PositionX = x,
            PositionY = y,
            Time = (uint)_clock.ElapsedMilliseconds
        }, cancellationToken);
    }

    /// <summary>Normal attack on <paramref name="vid"/>; returns the <see cref="DamageInfo"/> of that hit</summary>
    public async Task<DamageInfo> AttackAsync(uint vid, CancellationToken cancellationToken = default)
    {
        await PaceAttackAsync(cancellationToken);
        await Game.SendAsync(new Attack { Vid = vid, Time = (uint)_clock.ElapsedMilliseconds }, cancellationToken);
        var damage = await Game.WaitForAsync<DamageInfo>(d => d.Vid == vid, _timeout, cancellationToken);
        _lastAttack = _clock.Elapsed; // the server ran it, and the hits sent before it, before this
        _attackUnconfirmed = false;
        return damage;
    }

    private async Task PaceAttackAsync(CancellationToken cancellationToken)
    {
        var wait = _lastAttack + AttackInterval - _clock.Elapsed;
        if (wait > TimeSpan.Zero) await Task.Delay(wait.Value, cancellationToken);
        _lastAttack = _clock.Elapsed;
    }

    /// <summary>Says <paramref name="message"/> in normal chat (or runs it, if it starts with '/')</summary>
    public Task ChatAsync(string message, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);
        return Game.SendAsync(new ChatIncoming { MessageType = ChatMessageType.NORMAL, Message = message },
            cancellationToken);
    }

    /// <summary>
    /// Returns once the server has handled every packet sent before this call: the packets of one connection are
    /// handled in order, and a normal chat line comes back to the sender. Nearby players see the line too.
    /// </summary>
    public async Task SyncAsync(CancellationToken cancellationToken = default)
    {
        // with the account: bots near each other count their own lines, and one must not take another's for its own
        var line = $"sync {Username} {Interlocked.Increment(ref _syncs)}";
        await ChatAsync(line, cancellationToken);
        await Game.WaitForAsync<ChatOutcoming>(m => m.Message.EndsWith(": " + line, StringComparison.Ordinal),
            _timeout, cancellationToken);
        if (_attackUnconfirmed)
        {
            _attackUnconfirmed = false;
            _lastAttack = _clock.Elapsed; // the server ran the hits sent before the line
        }
    }

    /// <summary>Sends any client packet on the game connection; a normal hit (<see cref="Attack"/>) at <see cref="AttackInterval"/></summary>
    public async Task SendAsync<T>(T packet, CancellationToken cancellationToken = default)
        where T : IPacketSerializable
    {
        if (packet is Attack { SkillMotion: 0 })
        {
            await PaceAttackAsync(cancellationToken); // the server paces only these
            _attackUnconfirmed = true;
        }

        await Game.SendAsync(packet, cancellationToken);
    }

    private int _marketRequest;

    private uint NextMarketRequest() => (uint)Interlocked.Increment(ref _marketRequest);

    /// <summary>The market's counts and limits (<c>MarketOpen</c>): the status the server answers with</summary>
    public async Task<MarketStatus> MarketOpenAsync(CancellationToken cancellationToken = default)
    {
        var request = NextMarketRequest();
        await SendAsync(new MarketOpen { Request = request }, cancellationToken);
        return await WaitForAsync<MarketStatus>(m => m.Request == request, DefaultTimeout, cancellationToken);
    }

    /// <summary>One act of the market (sell, withdraw, buy, collect): the one reply of the server for it</summary>
    public async Task<MarketReply> MarketActAsync(MarketAct act, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(act);
        act.Request = NextMarketRequest();
        await SendAsync(act, cancellationToken);
        return await WaitForAsync<MarketReply>(m => m.Request == act.Request, DefaultTimeout, cancellationToken);
    }

    /// <summary>A search: the page the server answers with (the reply that follows it stays in the queue)</summary>
    public async Task<MarketPage> MarketSearchAsync(MarketSearch search, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(search);
        search.Request = NextMarketRequest();
        await SendAsync(search, cancellationToken);
        return await WaitForAsync<MarketPage>(m => m.Request == search.Request, DefaultTimeout, cancellationToken);
    }

    /// <summary>The quote of a listing: what the buyer pays and what the server knows about it</summary>
    public async Task<MarketQuoteResult> MarketQuoteAsync(uint number, CancellationToken cancellationToken = default)
    {
        var request = NextMarketRequest();
        await SendAsync(new MarketQuote { Request = request, Number = number }, cancellationToken);
        return await WaitForAsync<MarketQuoteResult>(m => m.Request == request, DefaultTimeout, cancellationToken);
    }

    /// <summary>The own lists: kind 0 what the account sells, 1 what waits in the box</summary>
    public async Task<MarketPage> MarketOwnAsync(byte kind, CancellationToken cancellationToken = default)
    {
        var request = NextMarketRequest();
        await SendAsync(new MarketOwn { Request = request, Kind = kind }, cancellationToken);
        return await WaitForAsync<MarketPage>(m => m.Request == request, DefaultTimeout, cancellationToken);
    }

    /// <inheritdoc cref="PacketConnection.SendRawAsync"/>
    internal Task SendRawAsync(ReadOnlyMemory<byte> bytes, CancellationToken cancellationToken = default) =>
        Game.SendRawAsync(bytes, cancellationToken);

    /// <inheritdoc cref="PacketConnection.WaitForAsync{T}"/>
    public Task<T> WaitForAsync<T>(Func<T, bool>? predicate, TimeSpan timeout,
        CancellationToken cancellationToken = default)
    {
        return Game.WaitForAsync(predicate, timeout, cancellationToken);
    }

    /// <summary>The next page of a quest dialogue the server shows this client</summary>
    public async Task<QuestPage> ReadQuestAsync(TimeSpan? timeout = null, CancellationToken cancellationToken = default)
    {
        var script = await WaitForAsync<QuestScript>(null, timeout ?? DefaultTimeout, cancellationToken);
        return QuestPage.Parse(script.Skin, script.Source);
    }

    /// <summary>Presses the choice at <paramref name="index"/> (0 is the first button) of the page on screen</summary>
    public Task AnswerQuestAsync(byte index, CancellationToken cancellationToken = default) =>
        SendAsync(new QuestAnswer { Answer = index }, cancellationToken);

    /// <summary>Presses the Next of the page (or closes its window)</summary>
    public Task ContinueQuestAsync(CancellationToken cancellationToken = default) =>
        AnswerQuestAsync(QuestPage.Continue, cancellationToken);

    /// <inheritdoc cref="PacketConnection.TryTake{T}"/>
    public bool TryTake<T>(Func<T, bool>? predicate, [MaybeNullWhen(false)] out T packet) =>
        Game.TryTake(predicate, out packet);

    /// <summary>Reader for the packets the auth (<see cref="MODE_AUTH"/>) or game server sends</summary>
    internal static IPacketReader GetPacketReader(string mode) =>
        PacketServices.GetRequiredKeyedService<IPacketReader>(mode);

    /// <summary>
    /// What the client does to colour a channel in its list: connects to the game port, asks the state (<c>StateCheck</c>, which needs no login) and
    /// returns what the server answers for each port it names
    /// </summary>
    public static async Task<IReadOnlyList<ServerStatus>> CheckStatusAsync(IPEndPoint game, TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(game);
        await using var client = new HeadlessClient("status", timeout ?? DefaultTimeout);
        await using var connection = await client.ConnectAsync("game", game, MODE_GAME, cancellationToken);
        await connection.WaitForAsync<GcPhase>(p => p.Phase == EPhase.LOGIN, client._timeout, cancellationToken);
        await connection.SendAsync(new StateCheckPacket(), cancellationToken);
        return (await connection.WaitForAsync<ServerStatusPacket>(null, client._timeout, cancellationToken)).Statuses;
    }

    private async Task<PacketConnection> ConnectAsync(string name, IPEndPoint endpoint, string mode,
        CancellationToken cancellationToken)
    {
        var service = mode == MODE_AUTH ? CipherService.Auth : CipherService.Game;
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                return await PacketConnection.ConnectAsync(name, endpoint, GetPacketReader(mode), Log, _timeout,
                    _cipherOptions, service, cancellationToken);
            }
            catch (IOException) when (_cipherOptions is not null && attempt < 4)
            {
                // the server closed during the negotiation (its limits): wait, longer each time and by chance
                var wait = TimeSpan.FromMilliseconds(100 * (1 << attempt) * (1 + RandomNumberGenerator.GetInt32(1000) / 1000.0));
                await Task.Delay(wait, cancellationToken);
            }
        }
    }

    private void Log(PacketConnection connection, bool sent, object packet) => Log(connection.Name, sent, packet);

    internal void Log(string connection, bool sent, object packet)
    {
        lock (_log)
        {
            if (!sent) Told(packet);
            _log.Enqueue(new PacketLogEntry(_clock.Elapsed, connection, sent, Redact(packet)));
            TrimLog();
        }
    }

    private void TrimLog()
    {
        while (_log.Count > _logLimit) _log.Dequeue();
    }

    /// <summary>
    /// The log ends up in bug reports: copies of the packets with the password, the session token and the
    /// XTEA key left out (rule 8 of CLAUDE.md). Other packets are kept as they are.
    /// </summary>
    internal static object Redact(object packet) => packet switch
    {
        LoginRequest login => new LoginRequest { Username = login.Username, Password = "***" },
        LoginSuccess success => new LoginSuccess { Result = success.Result },
        TokenLogin tokenLogin => new TokenLogin { Username = tokenLogin.Username },
        Characters list => new Characters { CharacterList = list.CharacterList, GuildIds = list.GuildIds, GuildNames = list.GuildNames },
        _ => packet
    };

    /// <summary><see cref="DisposeAsync"/> was called: the test closed this client</summary>
    public bool IsDisposed { get; private set; }

    public async ValueTask DisposeAsync()
    {
        IsDisposed = true;
        if (_game is not null)
        {
            await _game.DisposeAsync();
        }
    }
}

/// <summary>One packet of <see cref="HeadlessClient.PacketLog"/></summary>
public readonly record struct PacketLogEntry(TimeSpan Time, string Connection, bool Sent, object Packet)
{
    public override string ToString() =>
        $"{Time.TotalMilliseconds,7:0} ms {Connection} {(Sent ? ">>" : "<<")} {Packet.GetType().Name}";
}
