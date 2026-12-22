using System.Collections.Concurrent;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Pallasite.API;

namespace Pallasite.Game.Channels;

/// <summary>
/// One process for each map of a channel, as one process for each core id (S2-55): a map is claimed in the shared cache when it is loaded,
/// and a second process of the channel that holds the same map stops at the start, because two copies of one map keep two worlds in memory and
/// overwrite each other's registration. The claim has a short life that is renewed <b>from the moment it is taken</b> (a long load does not lose
/// it); a clean stop gives it back, a crash frees it in <see cref="Ttl"/>. A process that finds its claim taken by another does not stop by itself: the
/// map is <see cref="Lost"/> (the health says so, and nobody new is let in) and the error is logged each time it is found.
/// </summary>
public sealed class MapClaims(ICacheManager cache, ILogger<MapClaims> logger, TimeSpan? ttl = null) : BackgroundService
{
    public static readonly TimeSpan DefaultTtl = TimeSpan.FromSeconds(30);

    private readonly TimeSpan _ttl = ttl ?? DefaultTtl;
    private readonly string _instance = Guid.NewGuid().ToString("N");
    private readonly Dictionary<string, string> _keys = []; // key -> map
    private readonly ConcurrentDictionary<string, byte> _lost = new(StringComparer.Ordinal);
    private readonly Lock _lock = new();
    private readonly CancellationTokenSource _stop = new();
    private Task? _renewing;

    /// <summary>The maps whose claim another process holds now</summary>
    public IReadOnlyCollection<string> Lost => (IReadOnlyCollection<string>)_lost.Keys;

    public bool IsLost(string map) => _lost.ContainsKey(map);

    /// <summary>Takes the map for this process, or stops the start naming who has it</summary>
    public async Task ClaimAsync(ChannelInfo channel, string map)
    {
        ArgumentNullException.ThrowIfNull(channel);
        var key = channel.OwnerKey(map);
        bool taken;
        try
        {
            taken = await cache.SetIfAbsentAsync(key, _instance, _ttl);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            // a cache that cannot do it (none is shared, or it is away): the map loads without the claim, which is what the version before did
            logger.LogWarning(e, "The claim {Key} could not be made: the map {Map} is loaded without it", key, map);
            return;
        }

        if (!taken)
        {
            throw new FatalLoadException($"another process of channel {channel.Id} holds the map {map} on this cache. A map is held by one process of a channel; " +
                                         $"if that process crashed, it is free again within {_ttl.TotalSeconds:0} s");
        }

        lock (_lock)
        {
            _keys[key] = map;
            _renewing ??= RenewAsync(_stop.Token);
        }
    }

    /// <summary>One look at every claim: renewed, taken back if free, or lost. For the loop and for tests</summary>
    internal async Task RenewOnceAsync()
    {
        KeyValuePair<string, string>[] claims;
        lock (_lock) claims = [.. _keys];
        foreach (var (key, map) in claims)
        {
            try
            {
                if (await cache.ExpireIfEqualsAsync(key, _instance, _ttl) != 0 || await cache.SetIfAbsentAsync(key, _instance, _ttl))
                {
                    if (_lost.TryRemove(map, out _)) logger.LogWarning("The claim {Key} is this process's again", key);
                }
                else
                {
                    _lost[map] = 0;
                    logger.LogError("Another process took the claim {Key}: two processes of one channel hold the map {Map}. This one lets nobody new in", key, map);
                }
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                logger.LogWarning(e, "Could not renew {Key}", key);
            }
        }
    }

    private async Task RenewAsync(CancellationToken token)
    {
        using var timer = new PeriodicTimer(_ttl / 3);
        try
        {
            while (await timer.WaitForNextTickAsync(token)) await RenewOnceAsync();
        }
        catch (OperationCanceledException)
        {
            // stopping
        }
    }

    protected override Task ExecuteAsync(CancellationToken stoppingToken) => Task.CompletedTask; // the renewal starts with the first claim

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        await base.StopAsync(cancellationToken);
        await _stop.CancelAsync();
        if (_renewing is { } renewing) await renewing;
        string[] keys;
        lock (_lock) keys = [.. _keys.Keys];
        foreach (var key in keys)
        {
            try
            {
                await cache.DelIfEqualsAsync(key, _instance); // a clean stop gives the map back at once
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                logger.LogWarning(e, "Could not give back {Key}: it expires by itself", key);
            }
        }
    }

    public override void Dispose()
    {
        _stop.Cancel();
        _stop.Dispose();
        base.Dispose();
    }
}
