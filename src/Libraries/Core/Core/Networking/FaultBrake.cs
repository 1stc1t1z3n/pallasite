using System.Diagnostics.Metrics;
using System.Net;

namespace Pallasite.Core.Networking;

internal enum FaultVerdict
{
    Close,

    /// <summary>The brake comes on with this one: the one error is written, nobody is closed</summary>
    Trip,

    /// <summary>The brake is on: nobody is closed</summary>
    Braked
}

/// <summary>
/// The brake of <see cref="PacketLimitOptions.FaultsPerWindow"/> for one server: a fault of ours that makes a common handler
/// fail for everybody must not close every player. Connections over the limit from more than
/// <see cref="PacketLimitOptions.FaultBrakeAddresses"/> addresses in one window put the brake on, and it stays until two
/// windows pass with none over the limit: a connection says it is over once a window, so while a fault goes on up to almost
/// two windows lie between one report and the next. Addresses, so that one client with many connections does not put it on.
/// Only a connection over its limit comes here, from any thread: a small set under a lock.
/// </summary>
internal sealed class FaultBrake(int maxAddresses, TimeSpan window, TimeProvider time)
{
    // the name of the game's meter, which the service already exports; the auth server's closes are counted on it too
    private static readonly Meter Meter = new("Pallasite:Game");

    internal static readonly Counter<long> Closes = Meter.CreateCounter<long>("FaultCloses",
        description: "Connections closed for their failed or refused packets");

    /// <summary>Grows for as long as the brake is held on: at most once a window for each connection over its limit</summary>
    internal static readonly Counter<long> Braked = Meter.CreateCounter<long>("FaultsBraked",
        description: "Connections over their limit of failed or refused packets and not closed, the brake being on");

    private readonly Lock _lock = new();
    private readonly HashSet<(ulong Prefix, bool V6)> _addresses = []; // never more than maxAddresses + 1
    private long _since; // the first of the addresses being counted
    private long _last; // the last report while on
    private bool _on;

    /// <summary>A connection from <paramref name="address"/> is over its limit: what to do with it</summary>
    public FaultVerdict Over(IPAddress address)
    {
        if (maxAddresses <= 0) return FaultVerdict.Close;

        lock (_lock)
        {
            var now = time.GetTimestamp();
            if (_on ? time.GetElapsedTime(_last, now) >= 2 * window : time.GetElapsedTime(_since, now) >= window)
            {
                _addresses.Clear();
                _on = false;
            }

            _last = now;
            if (_on) return FaultVerdict.Braked;
            if (_addresses.Count == 0) _since = now;
            _addresses.Add(ConnectionLimiter.KeyOf(address));
            if (_addresses.Count <= maxAddresses) return FaultVerdict.Close;

            _on = true;
            return FaultVerdict.Trip;
        }
    }
}
