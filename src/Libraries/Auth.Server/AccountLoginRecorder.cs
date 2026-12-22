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

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var purging = PurgeEveryHourAsync(stoppingToken);
        try
        {
            while (await _queue.Reader.WaitToReadAsync(stoppingToken)) await WriteAsync();
        }
        catch (OperationCanceledException)
        {
            // stopping: what is left is written below
        }
        finally
        {
            _queue.Writer.TryComplete();
            while (await WriteAsync()) { } // all of it, a batch at a time
            await purging;
        }
    }

    /// <summary>Writes what was taken from the queue with a short limit of its own: stopping the process never drops a batch already taken</summary>
    private async Task<bool> WriteAsync()
    {
        var batch = new List<AccountLogin>();
        while (batch.Count < 200 && _queue.Reader.TryRead(out var login)) batch.Add(login);
        if (batch.Count == 0) return false;
        try
        {
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<AuthDbContext>();
            db.AccountLogins.AddRange(batch);
            await db.SaveChangesAsync(limit.Token);
        }
        catch (Exception e)
        {
            LogNotRecorded(logger, batch.Count, e.GetType().Name);
        }

        return true;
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

    [LoggerMessage(Level = LogLevel.Warning, Message = "The old logins were not purged ({Error})")]
    private static partial void LogNotPurged(ILogger logger, string error);
}
