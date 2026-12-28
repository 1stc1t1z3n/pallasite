using Microsoft.Extensions.Logging;
using Pallasite.Auth.PacketHandlers;

namespace Pallasite.Auth;

/// <summary>Where a login of the game stands, in the order it passes them</summary>
internal enum LoginStep
{
    Read,
    TurnAsked,
    CheckBegun,
    CheckDone,
    Ended,
}

/// <summary>
/// A login of the game that ended more than <see cref="Slow"/> after its request was read says so in the log, with the time of its
/// steps: at most one line in <see cref="Every"/>, with the number of the others. A quick login costs a few reads of the clock
/// </summary>
public sealed class SlowLogins(ILogger<LoginRequestHandler> logger, TimeProvider? time = null)
{
    internal static readonly TimeSpan Slow = TimeSpan.FromSeconds(5);
    internal static readonly TimeSpan Every = TimeSpan.FromSeconds(10);

    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly Lock _lock = new();
    private long _said;
    private int _others;

    /// <summary>For the tests only: told of each step of each login, by the name it asked with</summary>
    internal Action<string, LoginStep>? Watch { get; set; }

    internal long Now => _time.GetTimestamp();

    /// <summary>The times are those of <see cref="Now"/>; 0: the login did not get there</summary>
    internal void Ended(long read, long asked, long begun, long done)
    {
        var total = _time.GetElapsedTime(read);
        if (total <= Slow) return;

        int others;
        lock (_lock)
        {
            if (_said != 0 && _time.GetElapsedTime(_said) < Every)
            {
                _others++;
                return;
            }

            (_said, others, _others) = (Now, _others, 0);
        }

        logger.LogWarning(
            "A login ended {Total} ms after its request: password check asked at {Asked} ms, begun at {Begun} ms, done at {Done} ms (-1: not reached); {Others} more slow logins since the last such line",
            (long)total.TotalMilliseconds, At(read, asked), At(read, begun), At(read, done), others);
    }

    private long At(long read, long step) => step == 0 ? -1 : (long)_time.GetElapsedTime(read, step).TotalMilliseconds;
}
