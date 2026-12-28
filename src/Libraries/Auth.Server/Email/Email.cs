using System.Net;
using System.Net.Mail;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Pallasite.API;
using Pallasite.Core.Networking;
using Pallasite.Auth.Persistence;
using Pallasite.Auth.Persistence.Entities;
using Pallasite.Cache;

namespace Pallasite.Auth.Email;

public sealed record EmailMessage(string To, string Subject, string Body);

/// <summary>Sends one email. Which one is configured decides it: <c>Email:Smtp:*</c> or <c>Email:Folder</c> (development and tests)</summary>
public interface IEmailSender
{
    Task SendAsync(EmailMessage message, CancellationToken token);
}

/// <summary>
/// SMTP with .NET's own <see cref="SmtpClient"/> (no new dependency): <c>Email:Smtp:Host</c>, <c>Port</c> (587), <c>User</c>, <c>PasswordFile</c> or
/// <c>Password</c>, <c>From</c>; STARTTLS is always on. It does not do OAuth or modern providers' API: if one is chosen, a sender for it replaces this.
/// </summary>
public sealed class SmtpEmailSender(IConfiguration configuration) : IEmailSender
{
    public async Task SendAsync(EmailMessage message, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(message);
        var section = configuration.GetSection("Email:Smtp");
        using var client = new SmtpClient(section["Host"], int.TryParse(section["Port"], out var port) ? port : 587) { EnableSsl = true };
        var password = section["PasswordFile"] is { Length: > 0 } file ? (await File.ReadAllTextAsync(file, token)).Trim() : section["Password"];
        if (section["User"] is { Length: > 0 } user) client.Credentials = new NetworkCredential(user, password);
        using var mail = new MailMessage(section["From"]!, message.To, message.Subject, message.Body);
        await client.SendMailAsync(mail, token);
    }
}

/// <summary>
/// Writes each email as a text file in <c>Email:Folder</c>: for development and tests, where nothing must leave the machine.
/// The file is written whole under a temporary name and then renamed, so a reader that lists <c>*.txt</c> never sees a file
/// half written; the name is a number that grows with every email (also across senders in one process), so sorting the
/// names is sorting the emails in the order they were sent.
/// </summary>
public sealed class FolderEmailSender(IConfiguration configuration) : IEmailSender
{
    private static long _last = DateTime.UtcNow.Ticks;

    private static long Next()
    {
        while (true)
        {
            var last = Interlocked.Read(ref _last);
            var next = Math.Max(last + 1, DateTime.UtcNow.Ticks);
            if (Interlocked.CompareExchange(ref _last, next, last) == last) return next;
        }
    }

    public async Task SendAsync(EmailMessage message, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(message);
        var folder = configuration["Email:Folder"]!;
        Directory.CreateDirectory(folder);
        var name = Next().ToString("D19", System.Globalization.CultureInfo.InvariantCulture);
        var temporary = Path.Combine(folder, name + ".tmp");
        await File.WriteAllTextAsync(temporary, $"To: {message.To}\nSubject: {message.Subject}\n\n{message.Body}", token);
        File.Move(temporary, Path.Combine(folder, name + ".txt"));
    }
}

/// <summary>
/// Sends what is waiting in the outbox, again later when it fails, and erases the content of what was sent (the codes are in it). Each mail is
/// claimed before it is sent, so two login servers do not both send it, and only the holder of the claim writes what came of the send. A stop gives
/// the claim back. The claim of a process that died is free again after <see cref="ClaimFor"/>; one that died after the mail left and before it
/// wrote so sends it again: at least once.
/// </summary>
public sealed partial class EmailOutboxWorker(IServiceScopeFactory scopes, IEmailSender sender, IConfiguration configuration,
    ILogger<EmailOutboxWorker> logger, TimeProvider? time = null, IHostEnvironment? environment = null) : BackgroundService
{
    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly byte[]? _codeKey = AccountCodes.Key(configuration); // read at start: an unusable value stops it

    private readonly Guid _me = Guid.NewGuid();

    /// <summary>How long a claim holds. A send is given up well before (<see cref="SendFor"/>), so it does not outlive its claim</summary>
    internal static readonly TimeSpan ClaimFor = TimeSpan.FromMinutes(5), SendFor = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan CloseFor = TimeSpan.FromSeconds(10);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Email:Outbox:PollMilliseconds (2000 by default): how often it looks; tests ask for less
        var poll = int.TryParse(configuration["Email:Outbox:PollMilliseconds"], out var ms) && ms > 0 ? ms : 2000;
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(poll), _time);
        if (_codeKey is null && environment?.IsDevelopment() != true) LogNoCodeKey(logger);
        do
        {
            try
            {
                await SendDueAsync(stoppingToken);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                LogFailed(logger, e.GetType().Name);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    internal const int MaxAttempts = 8;

    /// <summary>The longest a password recovery waits to be handled: after a day it is no longer what somebody is waiting for</summary>
    internal static readonly TimeSpan ResetWaitLife = TimeSpan.FromHours(24);

    internal async Task SendDueAsync(CancellationToken token)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AuthDbContext>();
        var now = _time.GetUtcNow().UtcDateTime;
        await ProcessResetRequestsAsync(scope.ServiceProvider, db, now, token);

        // what cannot be sent any more (the code in it is dead, or the address is not one): its content goes
        foreach (var dead in await db.EmailOutbox.Where(x => x.SentAt == null && x.Attempts < MaxAttempts && x.ExpiresAt != null && x.ExpiresAt <= now).ToListAsync(token))
            GiveUp(dead);
        await db.SaveChangesAsync(token);

        foreach (var row in await db.EmailOutbox.Where(x => x.SentAt == null && x.NextAttemptAt <= now && x.Attempts < MaxAttempts
                                                   && (x.ClaimedUntil == null || x.ClaimedUntil <= now)
                                                   && (x.ExpiresAt == null || x.ExpiresAt > now)) // a row that expired after the clean-up above is not sent either
                       .OrderBy(x => x.CreatedAt).Take(20).ToListAsync(token))
        {
            if (!await ClaimAsync(db, row, token)) continue;
            try
            {
                if (!AccountCodes.IsAddress(row.Recipient))
                {
                    GiveUp(row); // accounts made in the game may hold any text as their email
                }
                else
                {
                    using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
                    limit.CancelAfter(SendFor);
                    await sender.SendAsync(new EmailMessage(row.Recipient, row.Subject, row.Body), limit.Token);
                    row.SentAt = now;
                    row.Recipient = row.Subject = row.Body = ""; // nothing of the owner or of the code stays
                }
            }
            catch (Exception e) when (!token.IsCancellationRequested) // the limit of SendFor too: the send failed, it is tried again
            {
                row.Attempts++;
                row.NextAttemptAt = now.AddSeconds(Math.Min(3600, 15 * Math.Pow(2, row.Attempts))); // the address is not logged
                if (row.Attempts >= MaxAttempts) GiveUp(row);
                LogFailed(logger, e.GetType().Name);
            }
            finally
            {
                await CloseAsync(db, row); // one by one: a failure further on does not send this one again
            }
        }

        var old = now.AddDays(-7);
        await db.EmailOutbox.Where(x => x.SentAt < old || (x.SentAt == null && x.Attempts >= MaxAttempts && x.CreatedAt < old)).ExecuteDeleteAsync(token);
    }

    /// <summary>One conditional update: of the processes that saw the row as due, one gets it. The row is read again, as it is now</summary>
    private async Task<bool> ClaimAsync(AuthDbContext db, EmailOutboxEntry row, CancellationToken token)
    {
        var now = _time.GetUtcNow().UtcDateTime;
        var claimed = await db.EmailOutbox
            .Where(x => x.Id == row.Id && x.SentAt == null && x.Attempts == row.Attempts && x.NextAttemptAt <= now
                        && (x.ClaimedUntil == null || x.ClaimedUntil <= now))
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.ClaimedBy, _me).SetProperty(x => x.ClaimedUntil, now + ClaimFor), token);
        if (claimed == 0) return false;
        await db.Entry(row).ReloadAsync(CancellationToken.None); // claimed: from here on it is closed, also in a stop
        return true;
    }

    /// <summary>
    /// Writes the row as the send left it and frees the claim, if the claim is still ours: who lost it writes nothing over the new owner.
    /// Not under the host's token: what was sent is written down also while stopping, and a send cut by the stop leaves the row as it was
    /// </summary>
    private async Task CloseAsync(AuthDbContext db, EmailOutboxEntry row)
    {
        using var limit = new CancellationTokenSource(CloseFor);
        await db.EmailOutbox.Where(x => x.Id == row.Id && x.ClaimedBy == _me)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.SentAt, row.SentAt).SetProperty(x => x.Attempts, row.Attempts)
                .SetProperty(x => x.NextAttemptAt, row.NextAttemptAt).SetProperty(x => x.Recipient, row.Recipient)
                .SetProperty(x => x.Subject, row.Subject).SetProperty(x => x.Body, row.Body)
                .SetProperty(x => x.ClaimedBy, (Guid?)null).SetProperty(x => x.ClaimedUntil, (DateTime?)null), limit.Token);
        db.Entry(row).State = EntityState.Detached; // written above: no later save writes it again
    }

    private static void GiveUp(EmailOutboxEntry row)
    {
        row.Attempts = MaxAttempts;
        row.Recipient = row.Subject = row.Body = "";
    }

    /// <summary>
    /// The requests for a forgotten password, after they were answered: find the account, skip staff and addresses that are not one, at most 3
    /// mails an hour per account, then the code and the mail. The request stored only what the site was given, so the answer was the same for any name.
    /// While the staff list is not known a request waits for it, at most <see cref="ResetWaitLife"/> (the site takes no more than
    /// <see cref="AuthSiteAccountsModule.MaxWaitingResets"/> at one time).
    /// </summary>
    private async Task ProcessResetRequestsAsync(IServiceProvider services, AuthDbContext db, DateTime now, CancellationToken token)
    {
        var tooOld = now - ResetWaitLife;
        await db.PasswordResetRequests.Where(x => x.CreatedAt < tooOld).ExecuteDeleteAsync(token);
        var shared = services.GetRequiredService<ICacheManager>().Shared;
        var staff = services.GetService<IStaffAccounts>() ?? services.GetRequiredService<CacheStaffAccounts>();
        foreach (var request in await db.PasswordResetRequests.OrderBy(x => x.CreatedAt).Take(20).ToListAsync(token))
        {
            try
            {
                var account = await AccountCodes.FindAsync(db, request.Identifier, token);
                bool? isStaff = null;
                if (account is not null && AccountCodes.IsAddress(account.Email))
                {
                    try
                    {
                        isStaff = await staff.IsStaffAsync(account.Id, token);
                    }
                    catch (Exception e) when (e is not OperationCanceledException)
                    {
                        LogFailed(logger, e.GetType().Name);
                    }

                    if (isStaff is null) continue; // the list is away: the request waits for it
                }

                if (account is not null && isStaff is false &&
                    await CountWindow.CountAsync(shared, $"site-cap:forgot-account:{account.Id:N}", TimeSpan.FromHours(1), new DateTimeOffset(now, TimeSpan.Zero)) <= AuthSiteAccountsModule.ResetMailsPerAccountPerHour)
                {
                    var language = request.Language is "pt" or "en" ? request.Language : account.Language;
                    var code = AccountCodes.Issue(db, _codeKey, account.Id, AccountCode.ResetPassword, AuthSiteAccountsModule.ResetLife, now);
                    AccountCodes.Mail(db, EmailTexts.ResetPassword(account.Email, language is "pt" ? "pt" : "en", account.Username, code), now, now + AuthSiteAccountsModule.ResetLife);
                    db.AccountEvents.Add(new AccountEvent { Id = Guid.NewGuid(), AccountId = account.Id, Kind = "reset-requested", At = now });
                }

                // the request goes in the same save as the code and the mail: of two login servers one deletes it, the save of the other fails whole
                db.PasswordResetRequests.Remove(request);
                await db.SaveChangesAsync(token);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                db.ChangeTracker.Clear();
                await db.PasswordResetRequests.Where(x => x.Id == request.Id).ExecuteDeleteAsync(token); // a request that fails is not tried for ever
                LogFailed(logger, e.GetType().Name);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Neither Auth:CodeKey nor Auth:Credential is set: the one-time codes of the site accounts are stored without a key")]
    private static partial void LogNoCodeKey(ILogger logger);

    [LoggerMessage(Level = LogLevel.Warning, Message = "An email could not be sent ({Reason}); it is tried again")]
    private static partial void LogFailed(ILogger logger, string reason);
}

/// <summary>The emails of the account, in Portuguese (Portugal) and in English, kept together. Only the code is put in</summary>
public static class EmailTexts
{
    public static EmailMessage ConfirmEmail(string to, string language, string code) => Pick(language,
        new(to, "Confirma o teu email", $"O teu código de confirmação é {code}. Vale 24 horas. Se não foste tu, ignora esta mensagem."),
        new(to, "Confirm your email", $"Your confirmation code is {code}. It is valid for 24 hours. If it was not you, ignore this message."));

    public static EmailMessage ResetPassword(string to, string language, string userName, string code) => Pick(language,
        new(to, "Código para a nova palavra-passe", $"A tua conta é {userName}. O teu código é {code}. Vale 30 minutos e só serve uma vez. Se não pediste, ignora esta mensagem: a tua palavra-passe não mudou."),
        new(to, "Code for your new password", $"Your account is {userName}. Your code is {code}. It is valid for 30 minutes and works once. If you did not ask for it, ignore this message: your password has not changed."));

    public static EmailMessage PasswordChanged(string to, string language) => Pick(language,
        new(to, "A tua palavra-passe mudou", "A palavra-passe da tua conta foi mudada. Se não foste tu, usa já a recuperação de palavra-passe e fala com a equipa."),
        new(to, "Your password was changed", "The password of your account was changed. If it was not you, use password recovery now and contact the team."));

    private static EmailMessage Pick(string language, EmailMessage pt, EmailMessage en) => language == "pt" ? pt : en;
}
