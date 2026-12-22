using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Pallasite.Auth.Persistence;
using Pallasite.Auth.Persistence.Entities;
using Pallasite.Game.Persistence;

namespace Pallasite.Auth;

/// <summary>
/// Erases the accounts whose 30 days of a requested deletion are over (S2-64, ADR-007). Per account: claim it (so that no other
/// process works on it), erase what the game holds (one transaction, <see cref="GameAccountEraser"/>), then turn the account row into a
/// tombstone and delete the rest of its personal data (one transaction). Each step can be repeated, so a cut in the middle is finished by
/// the next run. An account with a sanction in force, or with a staff character, is left as it is and looked at again later. Without the
/// game database in this process nothing is erased: half an erasure is worse than a late one.
/// </summary>
public sealed partial class AccountErasureWorker(IServiceScopeFactory scopes, ILogger<AccountErasureWorker> logger, TimeProvider? time = null)
    : BackgroundService
{
    private static readonly TimeSpan Claim = TimeSpan.FromMinutes(15);
    private const int BatchSize = 20;
    private readonly TimeProvider _time = time ?? TimeProvider.System;

    /// <summary>
    /// Runs in a row that failed, per account (kept in memory: a restart starts the count again). A failing run keeps the claim, so the owner cannot
    /// cancel; after <see cref="MaxFailures"/> the claim is let go, the account is looked at again a day later and the error is logged and written in the account's events.
    /// </summary>
    private readonly Dictionary<Guid, int> _failures = [];
    internal const int MaxFailures = 5;
    private static readonly TimeSpan GiveUpFor = TimeSpan.FromDays(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(10), _time);
        try
        {
            do
            {
                try
                {
                    await RunOnceAsync(stoppingToken);
                }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    LogFailed(logger, e.GetType().Name);
                }
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException)
        {
            // stopping
        }
    }

    /// <summary>The leader of these guilds changed in the database: the members that are online keep the old one until they are told (best effort: a lost message is covered by the checks of the guild actions)</summary>
    private async Task TellGuildsAsync(IServiceProvider services, System.Collections.ObjectModel.Collection<uint> guilds)
    {
        if (guilds.Count == 0 || services.GetService<Pallasite.API.ICacheManager>() is not { } cache) return;
        foreach (var guild in guilds)
        {
            try
            {
                await cache.Shared.PublishAsync(GuildChangedMessage.Channel, new GuildChangedMessage { GuildId = guild });
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                LogFailed(logger, e.GetType().Name);
            }
        }
    }

    /// <returns>How many accounts were erased in this run</returns>
    public async Task<int> RunOnceAsync(CancellationToken token)
    {
        await using var probe = scopes.CreateAsyncScope();
        if (probe.ServiceProvider.GetService<GameAccountEraser>() is null)
        {
            LogNoGameDatabase(logger);
            return 0;
        }

        // names that stayed in the table (a cleanup that failed after a commit) are tried again, whatever is due
        try
        {
            await probe.ServiceProvider.GetRequiredService<GameAccountEraser>().ScrubPendingAsync(token);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            LogFailed(logger, e.GetType().Name);
        }

        var now = _time.GetUtcNow().UtcDateTime;
        var due = await probe.ServiceProvider.GetRequiredService<AuthDbContext>().Accounts.AsNoTracking()
            .Where(x => x.DeletedAt == null && x.DeletionDueAt != null && x.DeletionDueAt <= now && (x.DeletionClaimedUntil == null || x.DeletionClaimedUntil < now))
            .OrderBy(x => x.DeletionDueAt).Select(x => x.Id).Take(BatchSize).ToListAsync(token);
        var erased = 0;
        foreach (var id in due)
        {
            try
            {
                if (await EraseAsync(id, token)) erased++;
                _failures.Remove(id);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                LogAccountFailed(logger, id, e.GetType().Name); // the claim runs out and the next run tries again
                await GiveUpAfterFailuresAsync(id, token);
            }
        }

        return erased;
    }

    private async Task<bool> EraseAsync(Guid id, CancellationToken token)
    {
        var now = _time.GetUtcNow().UtcDateTime;
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AuthDbContext>();

        // the claim: one process wins it; a crashed one loses it when the time passes
        var claimed = await db.Accounts.Where(x => x.Id == id && x.DeletedAt == null && x.DeletionDueAt != null && x.DeletionDueAt <= now
                                                   && (x.DeletionClaimedUntil == null || x.DeletionClaimedUntil < now))
            .ExecuteUpdateAsync(x => x.SetProperty(a => a.DeletionClaimedUntil, now + Claim), token);
        if (claimed != 1) return false;

        // a ban or a suspension in force is the record that keeps the person out: it waits until it ends
        if (await db.AccountSanctions.AnyAsync(x => x.AccountId == id && x.RevokedAt == null && (x.EndsAt == null || x.EndsAt > now), token))
        {
            await ReleaseAsync(db, id, token);
            return false;
        }

        var eraser = scope.ServiceProvider.GetRequiredService<GameAccountEraser>();
        // a sanction that arrives during the work is seen again inside the game transaction, where giving up costs nothing
        eraser.Proceed = async t => !await db.AccountSanctions.AnyAsync(x => x.AccountId == id && x.RevokedAt == null && (x.EndsAt == null || x.EndsAt > _time.GetUtcNow().UtcDateTime), t);
        // the claim must not end while the names are being scrubbed in batches
        eraser.Heartbeat = t => db.Accounts.Where(x => x.Id == id).ExecuteUpdateAsync(x => x.SetProperty(a => a.DeletionClaimedUntil, _time.GetUtcNow().UtcDateTime + Claim), t);
        var outcome = await eraser.EraseAsync(id, token);
        if (outcome != GameErasure.Done)
        {
            await ReleaseAsync(db, id, token); // Waiting: a held market row ends by time, the next run asks again
            if (outcome == GameErasure.Staff) LogStaff(logger, id);
            return false;
        }

        await TellGuildsAsync(scope.ServiceProvider, eraser.LeadershipMoved); // the game's half is committed
        var account = await db.Accounts.AsNoTracking().Where(x => x.Id == id).Select(x => new { x.Username, x.Email }).SingleAsync(token);
        var key = id.ToString("N");
        var password = BCrypt.Net.BCrypt.HashPassword(Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N"), 4); // nobody knows it: no way in
        await using var transaction = await db.Database.BeginTransactionAsync(token);
        await db.AccountCodes.Where(x => x.AccountId == id).ExecuteDeleteAsync(token);
        await db.AccountLogins.Where(x => x.AccountId == id).ExecuteDeleteAsync(token); // addresses and times of a person
        await db.EmailOutbox.Where(x => x.Recipient == account.Email).ExecuteDeleteAsync(token);
        await db.PasswordResetRequests.Where(x => x.Identifier == account.Username || x.Identifier == account.Email).ExecuteDeleteAsync(token);
        await db.AccountSanctions.Where(x => x.AccountId == id)
            .ExecuteUpdateAsync(x => x.SetProperty(s => s.Reason, "(erased)")
                .SetProperty(s => s.RevokeReason, s => s.RevokeReason == null ? null : "(erased)"), token);
        db.AccountEvents.Add(new AccountEvent { Id = Guid.NewGuid(), AccountId = id, Kind = "erased", At = now });
        await db.SaveChangesAsync(token);
        await db.Accounts.Where(x => x.Id == id).ExecuteUpdateAsync(x => x
            .SetProperty(a => a.Username, "del-" + key[..26])
            .SetProperty(a => a.Email, key + "@erased.invalid")
            .SetProperty(a => a.Password, password)
            .SetProperty(a => a.DeleteCode, "")
            .SetProperty(a => a.Language, (string?)null)
            .SetProperty(a => a.EmailConfirmed, false)
            .SetProperty(a => a.DeletedAt, now)
            .SetProperty(a => a.DeletionClaimedUntil, (DateTime?)null), token);
        await transaction.CommitAsync(token);
        LogErased(logger, id);
        return true;
    }

    internal async Task GiveUpAfterFailuresAsync(Guid id, CancellationToken token)
    {
        _failures[id] = _failures.GetValueOrDefault(id) + 1;
        if (_failures[id] < MaxFailures) return;

        _failures.Remove(id);
        var now = _time.GetUtcNow().UtcDateTime;
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AuthDbContext>();
        await db.Accounts.Where(x => x.Id == id && x.DeletedAt == null)
            .ExecuteUpdateAsync(x => x.SetProperty(a => a.DeletionClaimedUntil, (DateTime?)null).SetProperty(a => a.DeletionDueAt, now + GiveUpFor), token);
        db.AccountEvents.Add(new AccountEvent { Id = Guid.NewGuid(), AccountId = id, Kind = "erasure-failed", At = now });
        await db.SaveChangesAsync(token);
        LogGaveUp(logger, id, MaxFailures);
    }

    private static Task<int> ReleaseAsync(AuthDbContext db, Guid id, CancellationToken token) =>
        db.Accounts.Where(x => x.Id == id).ExecuteUpdateAsync(x => x.SetProperty(a => a.DeletionClaimedUntil, (DateTime?)null), token);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Account erasure is waiting: this process has no game database")]
    private static partial void LogNoGameDatabase(ILogger logger);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The account erasure run failed ({Error})")]
    private static partial void LogFailed(ILogger logger, string error);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Erasing account {Id} failed ({Error}); it is tried again")]
    private static partial void LogAccountFailed(ILogger logger, Guid id, string error);

    [LoggerMessage(Level = LogLevel.Error, Message = "Erasing account {Id} failed {Times} times in a row: the claim is let go (the owner can cancel) and it is tried again in a day")]
    private static partial void LogGaveUp(ILogger logger, Guid id, int times);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Account {Id} has a staff character: it is not erased")]
    private static partial void LogStaff(ILogger logger, Guid id);

    [LoggerMessage(Level = LogLevel.Information, Message = "Account {Id} was erased")]
    private static partial void LogErased(ILogger logger, Guid id);
}
