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
    public EServerStatus Status => StatusOf(Count, channel.MaxPlayers, channel.BusyPercent);

    internal static EServerStatus StatusOf(int count, int maxPlayers, int busyPercent)
    {
        if (count >= maxPlayers) return EServerStatus.ONLINE_FULL;
        return (long)count * 100 >= (long)maxPlayers * busyPercent ? EServerStatus.ONLINE_BUSY : EServerStatus.ONLINE;
    }

    public bool HasRoom => Count < channel.MaxPlayers;

    internal void Add() => Interlocked.Increment(ref _count);

    /// <summary>
    /// A place in the channel, taken in one step: the count and the limit are compared and moved together, so players who log in at the same
    /// moment cannot all pass for the last place. <paramref name="exempt"/> (a warp, who lost the connection, staff) takes one over the limit.
    /// Null: full. The seat gives the place back when it is disposed, unless <see cref="Seat.Keep"/> was called (the connection counts from there)
    /// </summary>
    internal Seat? Take(bool exempt)
    {
        if (exempt)
        {
            Interlocked.Increment(ref _count);
            return new Seat(this);
        }

        while (true)
        {
            var seen = Volatile.Read(ref _count);
            if (seen >= channel.MaxPlayers) return null;
            if (Interlocked.CompareExchange(ref _count, seen + 1, seen) == seen) return new Seat(this);
        }
    }

    internal sealed class Seat(ChannelState state) : IDisposable
    {
        private bool _kept;

        /// <summary>The connection counts from now: its end gives the place back</summary>
        public void Keep() => _kept = true;

        public void Dispose()
        {
            if (!_kept) Interlocked.Decrement(ref state._count);
        }
    }

    /// <summary>
    /// A player left the channel. One that lost its connection keeps its place for <see cref="ChannelInfo.ReservedSeconds"/>; one that was handed over
    /// to another core, or left on purpose (<c>/quit</c>, <c>/logout</c>), does not
    /// </summary>
    internal void Remove(Guid? account, bool handedOver, bool onPurpose = false)
    {
        Interlocked.Decrement(ref _count);
        if (account is not { } id || handedOver || onPurpose || channel.ReservedSeconds <= 0) return;
        _kept[id] = _time.GetTimestamp();
        if (_kept.Count > 1024) Prune();
    }

    /// <summary>The account lost its connection a moment ago: it comes back even to a full channel</summary>
    public bool KeepsAPlace(Guid account) =>
        _kept.TryGetValue(account, out var at) && _time.GetElapsedTime(at) < TimeSpan.FromSeconds(channel.ReservedSeconds);

    private long _lastPrune;

    /// <summary>At most once a second: a burst of losses does not walk the whole list for each one</summary>
    private void Prune()
    {
        var now = _time.GetTimestamp();
        if (_lastPrune != 0 && _time.GetElapsedTime(_lastPrune, now) < TimeSpan.FromSeconds(1)) return;
        _lastPrune = now;
        var keep = TimeSpan.FromSeconds(channel.ReservedSeconds);
        foreach (var (id, at) in _kept)
        {
            if (_time.GetElapsedTime(at) >= keep) _kept.TryRemove(id, out _);
        }
    }
}
