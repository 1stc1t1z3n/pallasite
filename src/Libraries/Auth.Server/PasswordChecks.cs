using System.Diagnostics;
using Microsoft.Extensions.Options;

namespace Pallasite.Auth;

/// <summary>What became of a password check asked from <see cref="PasswordChecks"/></summary>
public enum PasswordTurn
{
    Done,

    /// <summary>Not taken: too many wait, or too many of this address</summary>
    Full,

    /// <summary>Not made: whoever asked is no longer there</summary>
    Gone,
}

/// <summary>
/// Every password check and hash of the process takes its turn here. A check takes a whole core for a while, so only
/// <see cref="HostingOptions.PasswordChecksAtOnce"/> run at once, on threads of their own: whoever waits holds no thread,
/// and what follows a check runs on the thread pool, behind no other check. First come, first served. No more wait
/// than are served in <see cref="LongestWait"/>, at the speed of the fastest of the last ones, and no address holds more than
/// <see cref="HostingOptions.MaxConnectionsPerIp"/> of the places. The site's and the management's hold at most a third of
/// the places: the rest is for the logins of the game.
/// </summary>
public sealed class PasswordChecks : IDisposable
{
    internal static readonly TimeSpan LongestWait = TimeSpan.FromSeconds(15);

    // a hash of a low cost is checked in no time, and would leave the queue without a real bound
    private const double Shortest = 0.05;

    // looking for who left walks the queue under its lock: a crowd that finds it full does not do it one by one
    private static readonly TimeSpan LookEvery = TimeSpan.FromMilliseconds(250);

    private sealed record Waiting(Action Check, string? Address, bool Site, Func<bool>? Gone, TaskCompletionSource<PasswordTurn> Turn);

    // ponytail: a list under one lock, walked to count an address: a few hundred entries at most
    private readonly LinkedList<Waiting> _waiting = new();
    private readonly int _atOnce, _perAddress;
    private readonly TimeSpan _longestWait;
    // how long the last checks ran: the fastest tells the machine's speed, the slower ones had something in their way (the
    // first checks of a fresh start, a burst of connections) and would leave the queue far shorter than what it serves
    private readonly double[] _ran = new double[16];
    private int _nextRan;
    private long _looked;
    private readonly long[] _since; // by thread: when the check it runs began, 0 while it runs none
    private bool _stopped;

    public PasswordChecks(IOptionsMonitor<HostingOptions> hosting)
        : this((hosting ?? throw new ArgumentNullException(nameof(hosting))).Get(HostingOptions.MODE_AUTH))
    {
    }

    private PasswordChecks(HostingOptions options) : this(options.PasswordChecksAtOnce, options.MaxConnectionsPerIp, LongestWait, 0.2)
    {
    }

    /// <param name="atOnce">Checks that run at the same time</param>
    /// <param name="perAddress">Places of one address among those that wait; 0: no limit</param>
    /// <param name="longestWait">The queue holds what is served in this time</param>
    /// <param name="seconds">How long one check is taken to run before any was timed</param>
    internal PasswordChecks(int atOnce, int perAddress, TimeSpan longestWait, double seconds)
    {
        (_atOnce, _perAddress, _longestWait) = (Math.Max(1, atOnce), perAddress, longestWait);
        Array.Fill(_ran, seconds);
        _since = new long[_atOnce];
        for (var i = 0; i < _atOnce; i++)
        {
            var thread = i;
            new Thread(() => Work(thread)) { IsBackground = true, Name = "Password check" }.Start();
        }
    }

    /// <summary>Runs <paramref name="check"/> when its turn comes</summary>
    /// <param name="check">The hashing, and nothing else</param>
    /// <param name="address">The key of who asks (<see cref="Core.Networking.LoginFailures.IpKey"/>); null: not counted per address</param>
    /// <param name="gone">True when nobody waits for the answer any more; asked before the check, from any thread</param>
    /// <param name="site">Not a login of the game: the site's or the management's, and what is done in the background</param>
    public Task<PasswordTurn> RunAsync(Action check, string? address = null, Func<bool>? gone = null, bool site = false)
    {
        ArgumentNullException.ThrowIfNull(check);
        // the continuation goes to the thread pool: the thread of the check is free for the next one at once
        var turn = new TaskCompletionSource<PasswordTurn>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_waiting)
        {
            if (_stopped) return Task.FromResult(PasswordTurn.Full);
            if (IsFull(address, site) && Stopwatch.GetElapsedTime(_looked) >= LookEvery)
            {
                _looked = Stopwatch.GetTimestamp();
                DropGone();
            }

            if (IsFull(address, site)) return Task.FromResult(PasswordTurn.Full);
            _waiting.AddLast(new Waiting(check, address, site, gone, turn));
            Monitor.Pulse(_waiting);
        }

        return turn.Task;
    }

    private bool IsFull(string? address, bool site)
    {
        var places = Math.Max(_atOnce, (int)(_atOnce * _longestWait.TotalSeconds / _ran.Min()));
        return _waiting.Count >= places ||
               (site && _waiting.Count(x => x.Site) >= Math.Max(1, places / 3)) ||
               (address is not null && _perAddress > 0 && _waiting.Count(x => x.Address == address) >= _perAddress);
    }

    private void DropGone()
    {
        for (var node = _waiting.First; node is not null;)
        {
            var next = node.Next;
            if (node.Value.Gone?.Invoke() == true)
            {
                _waiting.Remove(node);
                node.Value.Turn.SetResult(PasswordTurn.Gone);
            }

            node = next;
        }
    }

    private void Work(int thread)
    {
        while (true)
        {
            Waiting next;
            lock (_waiting)
            {
                while (_waiting.Count == 0 && !_stopped) Monitor.Wait(_waiting);
                if (_stopped) return;
                next = _waiting.First!.Value;
                _waiting.RemoveFirst();
            }

            try
            {
                if (next.Gone?.Invoke() == true)
                {
                    next.Turn.SetResult(PasswordTurn.Gone);
                    continue;
                }

                var start = Stopwatch.GetTimestamp();
                Volatile.Write(ref _since[thread], start);
                try
                {
                    next.Check();
                }
                finally
                {
                    Volatile.Write(ref _since[thread], 0);
                }

                var seconds = Stopwatch.GetElapsedTime(start).TotalSeconds;
                lock (_waiting)
                {
                    _ran[_nextRan] = Math.Max(Shortest, seconds);
                    _nextRan = (_nextRan + 1) % _ran.Length;
                }

                next.Turn.SetResult(PasswordTurn.Done);
            }
            catch (Exception e)
            {
                next.Turn.SetException(e); // a hash that cannot be read: the caller's to handle
            }
        }
    }

    /// <summary>For the tests: how many wait, and for how long each of the checks that run has run</summary>
    internal (int Waiting, List<TimeSpan> Running) Snapshot()
    {
        lock (_waiting)
        {
            return (_waiting.Count, _since.Select((_, i) => Volatile.Read(ref _since[i])).Where(x => x != 0)
                .Select(x => Stopwatch.GetElapsedTime(x)).ToList());
        }
    }

    public void Dispose()
    {
        lock (_waiting)
        {
            _stopped = true;
            foreach (var x in _waiting) x.Turn.SetResult(PasswordTurn.Gone);
            _waiting.Clear();
            Monitor.PulseAll(_waiting);
        }
    }
}
