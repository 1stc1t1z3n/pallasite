using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Pallasite.API;

namespace Pallasite.Game.Channels;

/// <summary>
/// One process for each map of a channel, as one process for each core id (S2-55): a map is claimed in the shared cache when it is loaded,
/// and a second process of the channel that holds the same map stops at the start, because two copies of one map keep two worlds in memory and
/// overwrite each other's registration. The claim has a short life that this renews; a clean stop gives it back, a crash frees it in
/// <see cref="Ttl"/>.
/// </summary>
public sealed class MapClaims(ICacheManager cache, ILogger<MapClaims> logger) : BackgroundService
{
    public static readonly TimeSpan Ttl = TimeSpan.FromSeconds(30);

    private readonly string _instance = Guid.NewGuid().ToString("N");
    private readonly List<string> _keys = [];
    private readonly Lock _lock = new();

    /// <summary>Takes the map for this process, or stops the start naming who has it</summary>
    public async Task ClaimAsync(ChannelInfo channel, string map)
    {
        ArgumentNullException.ThrowIfNull(channel);
        var key = channel.OwnerKey(map);
        if (!await cache.SetIfAbsentAsync(key, _instance, Ttl))
        {
            throw new FatalLoadException($"another process of channel {channel.Id} holds the map {map} on this cache. A map is held by one process of a channel; " +
                                         $"if that process crashed, it is free again within {Ttl.TotalSeconds:0} s");
        }

        lock (_lock) _keys.Add(key);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Ttl / 3);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                string[] keys;
                lock (_lock) keys = [.. _keys];
                foreach (var key in keys)
                {
                    try
                    {
                        if (await cache.ExpireIfEqualsAsync(key, _instance, Ttl) == 0 && !await cache.SetIfAbsentAsync(key, _instance, Ttl))
                            logger.LogError("Another process took the map claim {Key}: two processes of one channel hold one map", key);
                    }
                    catch (Exception e) when (e is not OperationCanceledException)
                    {
                        logger.LogWarning(e, "Could not renew {Key}", key);
                    }
                }
            }
        }
        catch (OperationCanceledException)
        {
            // stopping
        }
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        await base.StopAsync(cancellationToken);
        string[] keys;
        lock (_lock) keys = [.. _keys];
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
}
