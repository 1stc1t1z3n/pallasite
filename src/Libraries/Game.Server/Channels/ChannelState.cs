using System.Collections.Concurrent;
using Pallasite.API.Game.Types;

namespace Pallasite.Game.Channels;

/// <summary>
/// How many players this channel has, the state it tells the clients (<see cref="Status"/>), and who may come in when it is full. A player counts
/// from its login at the game until its connection ends, so the select screen and the loading count too; a player on its way to another
/// core (a warp) does not count here after it left, and does not wait at the door of the next one. Counted in this process: a channel that is
/// one process is counted whole.
/// </summary>
public sealed class ChannelState(ChannelInfo channel, TimeProvider? time = null)
{
    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly ConcurrentDictionary<Guid, long> _kept = new();
    private int _count;

    /// <summary>Players in this channel now</summary>
    public int Count => Volatile.Read(ref _count);

    /// <summary>Full at <c>MaxPlayers</c>; busy from <c>BusyPercent</c> of it; else normal. Offline is no answer: the game opens its port after the world is loaded</summary>
    public EServerStatus Status
    {
        get
        {
            var count = (long)Count;
            if (count >= channel.MaxPlayers) return EServerStatus.ONLINE_FULL;
            return count * 100 >= (long)channel.MaxPlayers * channel.BusyPercent ? EServerStatus.ONLINE_BUSY : EServerStatus.ONLINE;
        }
    }

    public bool HasRoom => Count < channel.MaxPlayers;

    internal void Add() => Interlocked.Increment(ref _count);

    /// <summary>A player left the channel; one that did not hand over to another core keeps its place for <see cref="ChannelInfo.ReservedSeconds"/></summary>
    internal void Remove(Guid? account, bool handedOver)
    {
        Interlocked.Decrement(ref _count);
        if (account is not { } id || handedOver || channel.ReservedSeconds <= 0) return;
        _kept[id] = _time.GetTimestamp();
        if (_kept.Count > 1024) Prune();
    }

    /// <summary>The account lost its connection a moment ago: it comes back even to a full channel</summary>
    public bool KeepsAPlace(Guid account) =>
        _kept.TryGetValue(account, out var at) && _time.GetElapsedTime(at) < TimeSpan.FromSeconds(channel.ReservedSeconds);

    private void Prune()
    {
        var keep = TimeSpan.FromSeconds(channel.ReservedSeconds);
        foreach (var (id, at) in _kept)
        {
            if (_time.GetElapsedTime(at) >= keep) _kept.TryRemove(id, out _);
        }
    }
}
