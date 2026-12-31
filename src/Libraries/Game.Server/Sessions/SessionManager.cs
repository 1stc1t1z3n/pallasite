using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Pallasite.API;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game;

public sealed class SessionManager : ILoadable, IDisposable, IAsyncDisposable
{
    private const string OWNER_PREFIX = "account:core:";

    /// <summary>How long <c>core:alive:{id}</c> lives without being renewed (every third of it): a core that crashed
    /// frees its id by itself after it</summary>
    internal static readonly TimeSpan AliveTtl = TimeSpan.FromSeconds(15);

    private readonly ILogger _logger;
    private readonly ICacheManager _cacheManager;
    private readonly IGameServer _server;
    private readonly IServerBase _core;
    private readonly CancellationTokenSource _stop = new();
    private readonly string _instance = Guid.NewGuid().ToString("N");
    private Task _alive = Task.CompletedTask;
    private string? _aliveKey; // held by this process
    private Task _recheck = Task.CompletedTask;
    private readonly IServiceScopeFactory? _scopes;
    private readonly TimeSpan _recheckEvery;

    /// <summary>How often the open sessions are checked against the sanctions, in case this core lost the message</summary>
    public static readonly TimeSpan RecheckInterval = TimeSpan.FromMinutes(5);

    public SessionManager(ILogger<SessionManager> logger, ICacheManager cacheManager, IGameServer server,
        IServerBase core, IServiceScopeFactory? scopes = null, TimeSpan? recheckEvery = null)
    {
        _scopes = scopes;
        _recheckEvery = recheckEvery ?? RecheckInterval;
        _logger = logger;
        _cacheManager = cacheManager;
        _server = server;
        _core = core;
    }

    /// <summary>Shared key naming the core that owns the account's session, beside <c>account:token</c> and with
    /// the same TTL. Its value is <see cref="Owner"/>.</summary>
    public static string OwnerKey(Guid accountId) => OWNER_PREFIX + accountId;

    /// <summary>The core (its advertised address and port, as in <c>maps:*</c>) and the session key it owns</summary>
    public static string Owner(IServerBase core, uint sessionKey)
    {
        ArgumentNullException.ThrowIfNull(core);
        return $"{CoreId(core)}/{sessionKey}";
    }

    private static string CoreId(IServerBase core) => $"{core.AdvertisedIpAddress}:{core.Port}";

    internal static string AliveKey(IServerBase core) => $"core:alive:{CoreId(core)}";

    private void OnAuthDrop(Guid accountId)
    {
        foreach (var connection in _server.Connections)
        {
            if (connection.AccountId != accountId) continue;
            // the line leaves with the last packets of the close
            if (connection.Player is { } player) player.SendText(Texts.Session.EnteredElsewhere);
            connection.Close();
        }
    }

    /// <summary>S2-50: the mute of the account changed; its entity reads it again the next time it speaks</summary>
    private void OnMuteChanged(Guid accountId)
    {
        foreach (var connection in _server.Connections)
        {
            if (connection.AccountId == accountId && connection is IGameConnection { Player: PlayerEntity player })
            {
                player.Mute.Invalidate();
            }
        }
    }

    public async Task LoadAsync(CancellationToken token = default)
    {
        _logger.LogInformation("Initialize session manager");
        var sharedSubscriber = _cacheManager.Shared.Subscribe();
        var serverSubscriber = _cacheManager.Server.Subscribe();

        await DropOwnSessionsAsync(token);

        // Register the session message handlers
        sharedSubscriber.Register<Guid>("account:drop-connection", OnAuthDrop);
        sharedSubscriber.Register<Guid>("account:mute-changed", OnMuteChanged);

        // Listen for session messages
        sharedSubscriber.Listen();
        serverSubscriber.Listen();
        if (_scopes is not null) _recheck = RecheckLoopAsync(_stop.Token);
    }

    /// <summary>
    /// The messages of sanctions go through the shared cache, and a core that was not listening at that moment (a
    /// restart, a cut connection) never heard it. So, every <see cref="RecheckInterval"/> and outside the tick: one
    /// call to the auth server with the accounts that are in this core, the ones with a suspension or ban in force are
    /// closed, and every mute is read again the next time its player speaks. If the auth server does not answer, the
    /// sessions are left as they are and the next pass tries again.
    /// </summary>
    private async Task RecheckLoopAsync(CancellationToken token)
    {
        using var timer = new PeriodicTimer(_recheckEvery);
        try
        {
            while (await timer.WaitForNextTickAsync(token)) await RecheckAsync(token);
        }
        catch (OperationCanceledException)
        {
            // stopping
        }
    }

    internal async Task RecheckAsync(CancellationToken token = default)
    {
        if (_scopes is null) return;
        var ids = new HashSet<Guid>();
        foreach (var connection in _server.Connections)
        {
            if (connection.AccountId is { } id) ids.Add(id);
            if (connection is IGameConnection { Player: PlayerEntity player }) player.Mute.Invalidate();
        }

        if (ids.Count == 0) return;
        try
        {
            await using var scope = _scopes.CreateAsyncScope();
            var blocked = await scope.ServiceProvider.GetRequiredService<ISanctionService>()
                .BlockedAmongAsync(ids, token);
            foreach (var id in blocked) OnAuthDrop(id);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            _logger.LogWarning(e, "The sanctions of the open sessions could not be checked: trying again later");
        }
    }

    /// <summary>
    /// Frees the accounts whose session this core had when it went down. Before, every core wiped all of
    /// <c>account:*</c> (and <c>token:*</c>) when it started, and the cache is shared: restarting one core let the
    /// players online on another log in a second time, two sessions saving over each other (a dupe). A key without
    /// an owner (written before this) is left to its TTL, and so are login and warp tokens (30 s). When the id of
    /// this core may not be its own (an unspecified address), nothing is freed: the keys wait for their TTL. S2-55:
    /// another live process with the same id on this cache stops this one at the start.
    /// </summary>
    private async Task DropOwnSessionsAsync(CancellationToken stop)
    {
        var address = _core.AdvertisedIpAddress;
        if (address is null || address.Equals(IPAddress.Any) || address.Equals(IPAddress.IPv6Any))
        {
            _logger.LogWarning(
                "This core advertises no address of its own ({Address}): its sessions are not freed at start, " +
                "they expire on their own. Set Hosting:AdvertisedIpAddress", address);
            return;
        }

        // S2-55: one process per id on a cache, taken in one step (two starting at once: one wins). Two copies of one
        // channel each keep their own world in memory and save over each other's players
        var aliveKey = AliveKey(_core);
        if (!await Channels.Leases.TakeAsync(_cacheManager.Shared, aliveKey, _instance, AliveTtl, _logger, stop))
        {
            throw new FatalLoadException(
                $"another process runs the core {CoreId(_core)} on this cache. Stop it, or give this one its own " +
                $"Hosting:AdvertisedIpAddress and Port; a process that crashed frees it within {AliveTtl.TotalSeconds:0} s");
        }

        _aliveKey = aliveKey;
        _alive = KeepAliveAsync(aliveKey, _stop.Token);

        var mine = CoreId(_core) + "/";
        foreach (var ownerKey in await _cacheManager.Shared.KeysAsync(OWNER_PREFIX + "*"))
        {
            var owner = await _cacheManager.Shared.GetAsync<string>(ownerKey);
            if (owner is null || !owner.StartsWith(mine, StringComparison.Ordinal) ||
                !uint.TryParse(owner.AsSpan(mine.Length), out var sessionKey))
            {
                continue;
            }

            var accountId = ownerKey[OWNER_PREFIX.Length..];
            // One step, only while the owner is still this core: a warp's destination may take the session (same
            // key) at any moment, and then it is not this core's to free. A newer session (after a /logout here)
            // has another key and is left alone too.
            if (await _cacheManager.Shared.DelIfEqualsAsync(ownerKey, owner, $"account:token:{accountId}",
                    sessionKey) == 2)
            {
                await _cacheManager.Server.DelAsync($"account:{accountId}:game:select:selected-player");
            }
        }
    }

    /// <summary>
    /// A connection of this core whose account key is another session's closes: one character does not stand in two worlds.
    /// A key that is gone is not that: the next pong puts it back (SessionKeys.RenewSessionAsync)
    /// </summary>
    private async Task EndSessionsOfOthersAsync()
    {
        var checks = _server.Connections.ToArray().Select(async connection =>
        {
            if (connection is not IGameConnection { AccountId: { } accountId, SessionKey: not 0 } game) return;
            var current = await _cacheManager.Shared.GetAsync<uint>($"account:token:{accountId}");
            if (current != 0 && current != game.SessionKey)
            {
                _logger.LogWarning("The session of {AccountId} was taken while this core was away: this connection closes", accountId);
                connection.Close();
            }
        });
        await Task.WhenAll(checks); // the reads go out together, not one after the other
    }

    private async Task KeepAliveAsync(string aliveKey, CancellationToken token)
    {
        using var timer = new PeriodicTimer(AliveTtl / 3);
        try
        {
            while (await timer.WaitForNextTickAsync(token))
            {
                try
                {
                    // only while it is still this process's: one that lost it (the cache was away longer than the
                    // TTL) takes it back only if nobody has it now
                    if (await _cacheManager.Shared.ExpireIfEqualsAsync(aliveKey, _instance, AliveTtl) == 0)
                    {
                        if (!await _cacheManager.Shared.SetIfAbsentAsync(aliveKey, _instance, AliveTtl))
                        {
                            _logger.LogError("Another process took the core id of this one ({AliveKey}): two copies of " +
                                             "one channel run on this cache", aliveKey);
                        }
                        else
                        {
                            // this core was gone for the others for a while (it stalled longer than the TTL): a login may have freed its sessions
                            await EndSessionsOfOthersAsync();
                        }
                    }
                }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    _logger.LogWarning(e, "Could not renew {AliveKey}", aliveKey);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // stopping
        }
    }

    public void Dispose()
    {
        _stop.Cancel();
        _stop.Dispose();
    }

    /// <summary>A clean stop gives the id back at once: the next start does not wait for the TTL</summary>
    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
#pragma warning disable VSTHRD003 // this manager's own renewal, cancelled just above: it ends without the caller
        await _alive;
#pragma warning restore VSTHRD003
        if (_aliveKey is not null)
        {
            try
            {
                await _cacheManager.Shared.DelIfEqualsAsync(_aliveKey, _instance);
            }
            catch (Exception e)
            {
                _logger.LogWarning(e, "Could not give back {AliveKey}: it expires by itself", _aliveKey);
            }
        }

        _stop.Dispose();
    }
}
