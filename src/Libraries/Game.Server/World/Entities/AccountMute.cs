using Microsoft.Extensions.Logging;
using Pallasite.API;

namespace Pallasite.Game.World.Entities;

/// <summary>
/// What a player entity knows of the mute of its account (S2-50): read from the auth server when it first speaks, and
/// again after the message that says the mute changed and on every check of the open sessions (5 minutes). If the auth
/// server does not answer, the last mute known stays (none, if there was never one) and the next try waits
/// <see cref="RetryAfter"/>: the chat does not wait for the auth server more than once in that time.
/// </summary>
internal sealed class AccountMute
{
    public static readonly TimeSpan RetryAfter = TimeSpan.FromSeconds(10);

    private readonly object _gate = new();
    private int _version;
    private volatile bool _loaded;
    private volatile SanctionData? _mute;
    private long _retryAtTicks;

    public bool Loaded => _loaded;

    /// <summary>A change that arrives while the value is being read is not lost: a read that was already running does not count as loaded</summary>
    public void Invalidate()
    {
        lock (_gate)
        {
            _version++;
            _loaded = false;
        }
    }

    /// <summary>
    /// Reads the mute when it is not loaded (and the retry wait is over). The value is used for this line; it counts as loaded only when no
    /// <see cref="Invalidate"/> came while the read ran, so that a change announced meanwhile is read at the next line.
    /// </summary>
    internal async Task LoadAsync(ISanctionService sanctions, Guid accountId, DateTimeOffset now, ILogger logger, CancellationToken token)
    {
        if (_loaded || now.UtcTicks < Interlocked.Read(ref _retryAtTicks)) return;
        int version;
        lock (_gate) version = _version;
        try
        {
            var found = await sanctions.GetMuteAsync(accountId, token);
            lock (_gate)
            {
                if (_version == version)
                {
                    _mute = found;
                    _loaded = true;
                }
                else if (!_loaded)
                {
                    _mute = found; // the best known for this line; it is read again at the next one
                }

                // else: a newer read already ended, and this older one must not overwrite it
            }
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            Interlocked.Exchange(ref _retryAtTicks, (now + RetryAfter).UtcTicks);
            logger.LogWarning(e, "The mute of the account could not be read: keeping the last one known");
        }
    }

    /// <summary>In force at <paramref name="nowUtc"/>; <paramref name="secondsLeft"/> is 0 when it lasts until it is lifted</summary>
    public bool IsMuted(DateTime nowUtc, out int secondsLeft)
    {
        secondsLeft = 0;
        if (_mute is not { } mute) return false;
        if (mute.EndsAt is not { } end) return true;
        if (nowUtc >= end) return false;
        secondsLeft = (int)Math.Ceiling((end - nowUtc).TotalSeconds);
        return true;
    }

    /// <summary>
    /// True (and tells the player) if the account is muted now. The chat of the normal line, the shout and the whisper all
    /// ask this, so the mute holds in every way of talking.
    /// </summary>
    public static async ValueTask<bool> BlocksAsync(PlayerEntity entity, ISanctionService? sanctions, TimeProvider time,
        ILogger logger, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(entity);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(logger);
        var mute = entity.Mute;
        var now = time.GetUtcNow();
        if (sanctions is not null && entity.Connection.AccountId is { } accountId) await mute.LoadAsync(sanctions, accountId, now, logger, token);

        if (!mute.IsMuted(now.UtcDateTime, out var secondsLeft)) return false;
        var (text, a, b, c) = PlayerEntity.ChatBlock(secondsLeft);
        entity.SendText(text, a, b, c);
        return true;
    }
}
