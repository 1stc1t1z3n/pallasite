using System.Globalization;
using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types;
using Pallasite.Game.Extensions;

namespace Pallasite.Game.Channels;

/// <summary>What is known of another channel at one place: where its core for a map listens (null: closed there) and how full it is</summary>
public readonly record struct ChannelSeen(CoreHost? Core, EServerStatus Status);

/// <summary>
/// C3: the state of each channel in the shared cache. While its realm has more than one channel, a process that lets players in writes
/// <c>ch&lt;id&gt;:state:&lt;address&gt;</c> (its players) every <see cref="Every"/>, with a life of <see cref="Life"/>: no key, no channel. A clean
/// stop takes it away at once. Read on demand (<see cref="LookAsync"/>, two reads, never on the tick), so nothing is kept in memory.
/// </summary>
public sealed class ChannelBoard(ChannelInfo channel, ChannelState state, ICacheManager cache, IServiceProvider services, MapClaims claims,
    ILogger<ChannelBoard> logger, IHostApplicationLifetime? host = null) : BackgroundService
{
    internal static readonly TimeSpan Every = TimeSpan.FromSeconds(2);
    internal static readonly TimeSpan Life = TimeSpan.FromSeconds(15);

    private static string KeyOf(int id, string address) => $"ch{id}:state:{address}";

    /// <summary>The core of <paramref name="other"/> that holds <paramref name="map"/>, and its state. A cache that fails throws</summary>
    public async Task<ChannelSeen> LookAsync(ChannelEntry other, string map)
    {
        ArgumentNullException.ThrowIfNull(other);
        var closed = new ChannelSeen(null, EServerStatus.OFFLINE);
        // the address of a map outlives its process: the state, which does not, says that somebody is there
        var address = await cache.GetAsync<string?>(ChannelInfo.MapKey(other.Id, map)).ConfigureAwait(false);
        if (address is null || !IPEndPoint.TryParse(address, out var at) || at.Port == 0) return closed;
        var players = await cache.GetAsync<string?>(KeyOf(other.Id, address)).ConfigureAwait(false);
        if (!int.TryParse(players, NumberStyles.None, CultureInfo.InvariantCulture, out var count)) return closed;
        return new ChannelSeen(new CoreHost(at.Address, (ushort)at.Port), ChannelState.StatusOf(count, other.MaxPlayers, other.BusyPercent));
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (channel.All.Count < 2) return;
        // the first word of the stop, before the players are saved: nobody is sent to a channel that is closing
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken, host?.ApplicationStopping ?? default);
        string? key = null;
        try
        {
            var server = services.GetRequiredService<IServerBase>(); // here and not in the constructor: the server is itself a hosted service
            await server.Listening.WaitAsync(stop.Token);
            key = KeyOf(channel.Id, $"{server.AdvertisedIpAddress}:{server.Port}");
            using var timer = new PeriodicTimer(Every);
            do
            {
                await WriteAsync(key);
            } while (await timer.WaitForNextTickAsync(stop.Token));
        }
        catch (OperationCanceledException)
        {
            // the stop
        }

        if (key is null) return;
        try
        {
            await cache.DelAsync(key);
        }
        catch (Exception e)
        {
            logger.LogWarning(e, "Could not take {Key} away: it expires by itself", key);
        }
    }

    private async Task WriteAsync(string key)
    {
        try
        {
            // a map another process took lets nobody in: the channel says nothing until it is its own again
            if (claims.Lost.Count == 0) await cache.SetAsync(key, state.Count.ToString(CultureInfo.InvariantCulture), Life);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            logger.LogWarning(e, "The state of this channel could not be written ({Key}): tried again", key);
        }
    }
}
