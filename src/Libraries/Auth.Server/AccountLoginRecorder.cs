using System.Threading.Channels;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Pallasite.Auth.Persistence;
using Pallasite.Auth.Persistence.Entities;

namespace Pallasite.Auth;

/// <summary>
/// Writes the logins of the accounts that the owner sees (ADR-007, accesses). The login answers first and the row follows from here,
/// so the answer takes the same time for a known name and for an unknown one. A row that cannot be written is a warning, never a
/// failed login; what is waiting when the process stops is written before it ends. Rows older than <see cref="AccountLogin.KeepDays"/>
/// are deleted by time (every hour and at start), not only when somebody logs in.
/// </summary>
public sealed partial class AccountLoginRecorder(IServiceScopeFactory scopes, ILogger<AccountLoginRecorder> logger, TimeProvider? time = null)
    : BackgroundService
{
    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly Channel<AccountLogin> _queue = Channel.CreateBounded<AccountLogin>(
        new BoundedChannelOptions(10_000) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true });

    /// <summary>Hands the login over and returns at once</summary>
    public void Record(Guid accountId, bool succeeded) =>
        _queue.Writer.TryWrite(new AccountLogin { Id = Guid.NewGuid(), AccountId = accountId, At = _time.GetUtcNow().UtcDateTime, Succeeded = succeeded });

    /// <summary>
    /// The whole time the stop may take for the logins: what was waiting and the batch in flight share it, so a database that is down never
    /// holds the stop of the host (the other services stop after this one, the game's write queue among them)
    /// </summary>
    public TimeSpan StopLimit { get; init; } = TimeSpan.FromSeconds(3);

    private readonly CancellationTokenSource _stopping = new();

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var registration = stoppingToken.Register(StartStopClock);
        var purging = PurgeEveryHourAsync(stoppingToken);
        try
        {
            while (await _queue.Reader.WaitToReadAsync(stoppingToken)) await WriteAsync();
        }
        catch (OperationCanceledException)
        {
            // stopping: what is left is written below, within the stop limit
        }
        finally
        {
            _queue.Writer.TryComplete();
            StartStopClock(); // also when the loop ended another way
            var dropped = 0;
            while (await WriteAsync() is var (result, taken) && result != Write.Empty)
            {
                if (result != Write.Failed) continue;
                dropped = taken + _queue.Reader.Count; // the first failure ends it: the rest would fail the same way
                break;
            }

            if (dropped > 0) LogDropped(logger, dropped);
            await purging;
        }
    }

    public override void Dispose()
    {
        _stopping.Dispose();
        base.Dispose();
    }

    /// <summary>The stop limit starts to run (a host that gave up and disposed this already is not an error)</summary>
    private void StartStopClock()
    {
        try
        {
            _stopping.CancelAfter(StopLimit);
        }
        catch (ObjectDisposedException)
        {
            // disposed: nothing is waiting any more
        }
    }

    private enum Write { Empty, Written, Failed }

    /// <summary>Writes what was taken from the queue, with a limit of 10 s that the stop limit also cuts short</summary>
    private async Task<(Write Result, int Taken)> WriteAsync()
    {
        var batch = new List<AccountLogin>();
        while (batch.Count < 200 && _queue.Reader.TryRead(out var login)) batch.Add(login);
        if (batch.Count == 0) return (Write.Empty, 0);
        var scope = scopes.CreateAsyncScope();
        Task? save = null;
        CancellationTokenSource? limit = null;
        try
        {
            limit = CancellationTokenSource.CreateLinkedTokenSource(_stopping.Token);
            limit.CancelAfter(TimeSpan.FromSeconds(10));
            var db = scope.ServiceProvider.GetRequiredService<AuthDbContext>();
            db.AccountLogins.AddRange(batch);
            save = db.SaveChangesAsync(limit.Token);
            await save.WaitAsync(limit.Token); // a driver that does not obey the token is left behind, not waited for
            return (Write.Written, batch.Count);
        }
        catch (Exception e)
        {
            LogNotRecorded(logger, batch.Count, e.GetType().Name);
            return (Write.Failed, batch.Count);
        }
        finally
        {
            if (save is null || save.IsCompleted)
            {
                limit?.Dispose();
                await scope.DisposeAsync();
            }
            else
            {
                _ = ReleaseAsync(save, limit, scope); // the scope goes when the abandoned write ends
            }
        }
    }

    private static async Task ReleaseAsync(Task save, CancellationTokenSource? limit, AsyncServiceScope scope)
    {
        try
        {
#pragma warning disable VSTHRD003 // the write was started by the caller and is only waited for here
            await save;
#pragma warning restore VSTHRD003
        }
        catch (Exception)
        {
            // already logged as a failed batch
        }

        limit?.Dispose();
        await scope.DisposeAsync();
    }

    private async Task PurgeEveryHourAsync(CancellationToken token)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromHours(1), _time);
        try
        {
            do
            {
                await PurgeAsync(token);
            }
            while (await timer.WaitForNextTickAsync(token));
        }
        catch (OperationCanceledException)
        {
            // stopping
        }
    }

    /// <summary>Deletes the rows older than the keeping time; returns how many</summary>
    public async Task<int> PurgeAsync(CancellationToken token)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var old = _time.GetUtcNow().UtcDateTime.AddDays(-AccountLogin.KeepDays);
            return await scope.ServiceProvider.GetRequiredService<AuthDbContext>().AccountLogins.Where(x => x.At < old).ExecuteDeleteAsync(token);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            LogNotPurged(logger, e.GetType().Name);
            return 0;
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "{Count} login(s) of accounts were not recorded ({Error})")]
    private static partial void LogNotRecorded(ILogger logger, int count, string error);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Stopping: {Count} login record(s) were dropped (the database did not take them in time)")]
    private static partial void LogDropped(ILogger logger, int count);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The old logins were not purged ({Error})")]
    private static partial void LogNotPurged(ILogger logger, string error);
}
