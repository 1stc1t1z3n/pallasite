using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Pallasite.API;

namespace Pallasite.Game.Channels;

/// <summary>
/// A while after the start: if the list gives the channel an entry port, somebody of the channel must listen on it. Cores of a channel register
/// their maps in the cache with their address, so the entry is there when one of those ends in its port. A warning, once, and not a stop: the
/// entry may be a process that starts later.
/// </summary>
public sealed class ChannelEntryWatch(ChannelInfo channel, ICacheManager cache, ILogger<ChannelEntryWatch> logger, TimeSpan? wait = null) : BackgroundService
{
    internal static readonly TimeSpan DefaultWait = TimeSpan.FromSeconds(30);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (channel.EntryPort == 0) return;
        try
        {
            await Task.Delay(wait ?? DefaultWait, stoppingToken);
            if (!await EntryIsUpAsync())
                logger.LogWarning("Channel {Id}: nobody of the channel has registered a map on port {Port}, the entry of Game:Channels. Clients cannot come in until it starts",
                    channel.Id, channel.EntryPort);
        }
        catch (OperationCanceledException)
        {
            // the stop
        }
    }

    /// <summary>A core of this channel registered the entry address (the port, and the host when the list gives one)</summary>
    internal async Task<bool> EntryIsUpAsync()
    {
        foreach (var key in await cache.KeysAsync(channel.MapKeys))
        {
            if (channel.Entry is { } entry && (await cache.GetAsync<string>(key)) is { } address && ChannelInfo.IsEntryAddress(entry, address, hostRequired: false)) return true;
        }

        return false;
    }
}
