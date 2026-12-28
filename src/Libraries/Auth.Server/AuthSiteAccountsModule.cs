using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Net;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Pallasite.API;
using Pallasite.Auth.Email;
using Pallasite.Auth.Persistence;
using Pallasite.Auth.Persistence.Entities;
using Pallasite.Cache;
using Pallasite.Core.Networking;
using Pallasite.Management;

namespace Pallasite.Auth;

public sealed record RegisterRequest(string UserName, string Email, string Password, string? PlayerAddress, string? Language = null);

public sealed record ChangePasswordRequest(string OldPassword, string NewPassword, string? PlayerAddress, string? Language = null);

public sealed record ForgotPasswordRequest(string Identifier, string? PlayerAddress, string? Language = null);

public sealed record ResetPasswordRequest(string Identifier, string Code, string NewPassword, string? PlayerAddress, string? Language = null);

public sealed record CodeRequest(string Code, string? PlayerAddress = null);

public sealed record SendCodeRequest(string? Language = null);

public sealed record PasswordProofRequest(string Password, string? PlayerAddress);

/// <summary>Every answer of these routes: a stable word the site follows (see the ADR). <c>DueUtc</c> only for a scheduled deletion</summary>
public sealed record SiteResult(string Result, Guid? AccountId = null, DateTime? DueUtc = null);

public sealed record PlayerSanctionView(Guid Id, string Kind, string Reason, DateTime StartsAtUtc, DateTime? EndsAtUtc);

/// <summary>What the owner sees of the account. The characters are the game server's (<c>/accounts/mine/{id}/characters</c>)</summary>
public sealed record OwnAccount(Guid Id, string UserName, string MaskedEmail, bool EmailConfirmed, DateTime CreatedUtc,
    DateTime? DeletionDueUtc, IReadOnlyList<PlayerSanctionView> ActiveSanctions);

/// <summary>A login of the account: when and whether the password was right (<c>ok</c> or <c>wrong-password</c>). No address</summary>
public sealed record OwnLogin(DateTime AtUtc, string Result);

/// <summary>A thing done to the account through the site (see <c>account_events</c>)</summary>
public sealed record OwnEvent(string Kind, DateTime AtUtc);

/// <summary>
/// Everything the server keeps about the account that is the owner's own (ADR-007, personal data): the email in full, because it is the
/// owner who asks. Never the password hash, the delete code, an address, nor what the staff wrote about the account.
/// </summary>
public sealed record OwnPersonalData(Guid Id, string UserName, string Email, bool EmailConfirmed, string? Language, DateTime CreatedUtc,
    DateTime? LastLoginUtc, DateTime? DeletionDueUtc, IReadOnlyList<PlayerSanctionView> ActiveSanctions, IReadOnlyList<OwnLogin> Logins,
    IReadOnlyList<OwnEvent> Events);

/// <summary>The answer when the password was right; when it was not, a <see cref="SiteResult"/> says why</summary>
public sealed record OwnPersonalDataReply(string Result, OwnPersonalData Data);

/// <summary>
/// The account of the player for the site (ADR-007, scope Site). The credential of the site is not enough to take an account: the login
/// server asks for the proof itself. A password is changed with the old one (or with a code sent to the owner's email by this server), an
/// email is confirmed with a code, a deletion is asked or given up with the password. Every answer is the same whether the account exists
/// where that matters, and a hash is always calculated.
/// </summary>
public sealed partial class AuthSiteAccountsModule(IConfiguration configuration, TimeProvider? time = null) : IManagementModule
{
    public const int DeletionDays = 30, UnconfirmedHours = 24, RegistrationsPerHourPerAddress = 5;
    public const int PerAccountPerHour = 10, PerCredentialPerHour = 300, MaxCodeAttempts = 5;
    internal static readonly TimeSpan ConfirmLife = TimeSpan.FromHours(24), ResetLife = TimeSpan.FromMinutes(30);
    internal const int ResetMailsPerAccountPerHour = 3, MaxWaitingResets = 1000;
    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private static readonly Regex UserNameRule = UserNameRegex();

    [GeneratedRegex("^[A-Za-z0-9_]{4,30}$")]
    private static partial Regex UserNameRegex();

    private bool EmailAvailable => configuration["Email:Folder"] is { Length: > 0 } || configuration["Email:Smtp:Host"] is { Length: > 0 };

    public void Map(ManagementRoutes routes)
    {
        ArgumentNullException.ThrowIfNull(routes);
        routes.Post("/accounts", ManagementScope.Site, RegisterAsync, 2048);
        routes.Get("/accounts/mine/{id:guid}", ManagementScope.Site, OwnAsync);
        routes.Get("/accounts/mine/{id:guid}/logins", ManagementScope.Site, LoginsAsync);
        routes.Post("/accounts/mine/{id:guid}/personal-data", ManagementScope.Site, PersonalDataAsync, 512);
        routes.Post("/accounts/mine/{id:guid}/email/send-code", ManagementScope.Site, SendConfirmationAsync, 512);
        routes.Post("/accounts/mine/{id:guid}/email/confirm", ManagementScope.Site, ConfirmEmailAsync, 512);
        routes.Put("/accounts/mine/{id:guid}/password", ManagementScope.Site, ChangePasswordAsync, 1024);
        routes.Post("/accounts/forgot-password", ManagementScope.Site, ForgotPasswordAsync, 1024);
        routes.Post("/accounts/reset-password", ManagementScope.Site, ResetPasswordAsync, 1024);
        routes.Post("/accounts/mine/{id:guid}/deletion", ManagementScope.Site, RequestDeletionAsync, 512);
        routes.Post("/accounts/mine/{id:guid}/deletion/cancel", ManagementScope.Site, CancelDeletionAsync, 512);
    }

    private static Guid Id(ManagementCall call) => Guid.Parse((string)call.Http.Request.RouteValues["id"]!);

    private static IResult Reply(string result, Guid? id = null, DateTime? due = null) => Results.Json(new SiteResult(result, id, due), ManagementJson.Strict);

    private static string Lang(string? language) => language is "pt" ? "pt" : "en";

    /// <summary>The client takes 16 characters at most; the site asks for 10 to 16 of printable ASCII</summary>
    private static bool PasswordOk(string? password) => password is { Length: >= 10 and <= 16 } && password.All(c => c is > ' ' and <= '~');

    private static bool EmailOk(string? email) =>
        email is { Length: >= 5 and <= 100 } && email.Count(c => c == '@') == 1 && !email.StartsWith('@') && !email.EndsWith('@') &&
        email.All(c => c is > ' ' and <= '~') && !email.EndsWith("@erased.invalid", StringComparison.OrdinalIgnoreCase) && email[(email.IndexOf('@', StringComparison.Ordinal) + 1)..].Contains('.', StringComparison.Ordinal) &&
        AccountCodes.IsAddress(email);

    /// <summary>
    /// A cap that does not depend on what the site says (the address is declared by the site): per account and for the whole credential,
    /// per hour (<see cref="CountWindow"/>). False when it is over.
    /// </summary>
    internal static async Task<bool> WithinCapsAsync(ManagementCall call, string purpose, string subject, int perCredential = PerCredentialPerHour)
    {
        var shared = call.Services.GetRequiredService<ICacheManager>().Shared;
        var now = call.Services.GetRequiredService<TimeProvider>().GetUtcNow();
        var one = await CountWindow.CountAsync(shared, $"site-cap:{purpose}:{subject}", TimeSpan.FromHours(1), now);
        var all = await CountWindow.CountAsync(shared, $"site-cap:{purpose}:all", TimeSpan.FromHours(1), now);
        return one <= PerAccountPerHour && all <= perCredential;
    }

    /// <summary>The hash of a password, or null when too many are being made already (the same few cores as the checks)</summary>
    private static async Task<string?> HashAsync(ManagementCall call, string password, IPAddress? address = null)
    {
        var hash = "";
        var turn = await call.Services.GetRequiredService<PasswordChecks>().RunAsync(() => hash = BCrypt.Net.BCrypt.HashPassword(password, PasswordHasher.Cost),
            address is null ? null : LoginFailures.IpKey(address), () => call.Token.IsCancellationRequested, site: true);
        return turn == PasswordTurn.Done ? hash : null;
    }

    // ---- the codes: hashed, short, once, a few tries ----

    /// <summary>
    /// Counts the try per account AND per address (an hour, 5 tries), so a stranger spends his own tries and cannot burn the owner's code; the
    /// code itself also dies after 20 tries in all. The count of a pair is cleared when the code is right.
    /// </summary>
    private async Task<bool> RedeemAsync(ManagementCall call, AuthDbContext db, Guid account, short purpose, string code, System.Net.IPAddress address)
    {
        var token = call.Token;
        var shared = call.Services.GetRequiredService<ICacheManager>().Shared;
        var pair = $"code-tries:{account:N}:{purpose}:{LoginFailures.IpKey(address)}";
        var started = _time.GetUtcNow();
        if (await CountWindow.CountAsync(shared, pair, TimeSpan.FromHours(1), started) > MaxCodeAttempts) return false;
        var now = _time.GetUtcNow().UtcDateTime;
        var row = await db.AccountCodes.AsNoTracking().Where(x => x.AccountId == account && x.Purpose == purpose && x.UsedAt == null && x.ExpiresAt > now)
            .OrderByDescending(x => x.CreatedAt).FirstOrDefaultAsync(token);
        if (row is null) return false;
        if (await db.AccountCodes.Where(x => x.Id == row.Id && x.UsedAt == null && x.Attempts < 20)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.Attempts, x => (short)(x.Attempts + 1)), token) == 0) return false;
        if (!CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(row.CodeHash), Encoding.ASCII.GetBytes(AccountCodes.Hash(ServiceCredential.Read(configuration), account, purpose, code)))) return false;
        if (await db.AccountCodes.Where(x => x.Id == row.Id && x.UsedAt == null).ExecuteUpdateAsync(s => s.SetProperty(x => x.UsedAt, now), token) != 1) return false;
        await shared.DelAsync(CountWindow.Key(pair, TimeSpan.FromHours(1), started));
        return true;
    }

    private void Event(AuthDbContext db, Guid account, string kind) =>
        db.AccountEvents.Add(new AccountEvent { Id = Guid.NewGuid(), AccountId = account, Kind = kind, At = _time.GetUtcNow().UtcDateTime });

    // ---- register and confirm ----

    private async Task<IResult> RegisterAsync(ManagementCall call)
    {
        var body = await ManagementJson.ReadAsync<RegisterRequest>(call.Http);
        if (body is null || !AuthManagementModule.TryRequiredAddress(body.PlayerAddress, out var address)) return Results.BadRequest();
        if (!EmailAvailable) return Reply("email-unavailable");
        var shared = call.Services.GetRequiredService<ICacheManager>().Shared;
        // by address (IPv6 by /64, like the logins), and for the whole credential whatever address the site says
        if (await CountWindow.CountAsync(shared, "register:" + LoginFailures.IpKey(address), TimeSpan.FromHours(1), _time.GetUtcNow()) > RegistrationsPerHourPerAddress ||
            await CountWindow.CountAsync(shared, "site-cap:register:all", TimeSpan.FromHours(1), _time.GetUtcNow()) > 200) return Reply("too-many-attempts");
        // the hash before the rest, always: the time says nothing about the name or the email being taken
        if (await HashAsync(call, PasswordOk(body.Password) ? body.Password : "refused-password", address) is not { } hash)
            return Results.StatusCode(StatusCodes.Status429TooManyRequests);
        if (!UserNameRule.IsMatch(body.UserName ?? "") || !EmailOk(body.Email) || !PasswordOk(body.Password)) return Reply("refused");

        var db = call.Services.GetRequiredService<AuthDbContext>();
        var now = _time.GetUtcNow().UtcDateTime;
        var name = (body.UserName ?? "").ToLowerInvariant();
        var email = (body.Email ?? "").Trim().ToLowerInvariant();
        // an account that was not confirmed in time frees its name and its email
        var stale = now.AddHours(-UnconfirmedHours);
#pragma warning disable CA1862 // EF translates ToLower, not Equals with a comparison
        try
        {
            await db.Accounts.Where(a => !a.EmailConfirmed && a.CreatedAt < stale && (a.Username.ToLower() == name || a.Email.ToLower() == email) &&
                !db.AccountCodes.Any(c => c.AccountId == a.Id && c.UsedAt == null && c.ExpiresAt > now))
                .ExecuteDeleteAsync(call.Token);
        }
        catch (DbUpdateException)
        {
            // it has something that holds it (a sanction): it stays and the name stays taken
        }

        if (await db.Accounts.AnyAsync(a => a.Username.ToLower() == name, call.Token)) return Reply("name-taken");
        if (await db.Accounts.AnyAsync(a => a.Email.ToLower() == email, call.Token)) return Reply("email-taken");
#pragma warning restore CA1862
        var account = new Account
        {
            Id = Guid.NewGuid(), Username = body.UserName!, Password = hash, Email = body.Email!.Trim(), Status = 1, EmailConfirmed = false,
            Language = body.Language is "pt" or "en" ? body.Language : null, CreatedAt = now, UpdatedAt = now, DeleteCode = RandomNumberGenerator.GetInt32(10_000_000).ToString("D7", System.Globalization.CultureInfo.InvariantCulture),
        };
        db.Accounts.Add(account);
        AccountCodes.Mail(db, EmailTexts.ConfirmEmail(account.Email, Lang(body.Language ?? account.Language), AccountCodes.Issue(db, ServiceCredential.Read(configuration), account.Id, AccountCode.ConfirmEmail, ConfirmLife, now)), now, now + ConfirmLife);
        try
        {
            await db.SaveChangesAsync(call.Token);
        }
        catch (DbUpdateException e) when (AccountNames.Violates(e))
        {
            return Reply("name-taken"); // two at once with the same name: the index let the other win
        }
        catch (DbUpdateException e) when (AccountNames.Violates(e, AccountNames.EMAIL_INDEX))
        {
            return Reply("email-taken"); // the same for the e-mail
        }

        return Reply("created", account.Id);
    }

    private async Task<IResult> SendConfirmationAsync(ManagementCall call)
    {
        var id = Id(call);
        var body = await ManagementJson.ReadAsync<SendCodeRequest>(call.Http);
        if (body is null) return Results.BadRequest();
        if (!EmailAvailable) return Reply("email-unavailable");
        var db = call.Services.GetRequiredService<AuthDbContext>();
        var a = await db.Accounts.FirstOrDefaultAsync(x => x.Id == id, call.Token);
        if (a is null) return ManagementJson.NotFound("account-not-found");
        if (!await WithinCapsAsync(call, "send-code", id.ToString("N"))) return Reply("too-many-attempts");
        if (a.EmailConfirmed) return Reply("already-confirmed");
        var now = _time.GetUtcNow().UtcDateTime;
        AccountCodes.Mail(db, EmailTexts.ConfirmEmail(a.Email, Lang(body.Language ?? a.Language), AccountCodes.Issue(db, ServiceCredential.Read(configuration), id, AccountCode.ConfirmEmail, ConfirmLife, now)), now, now + ConfirmLife);
        await db.SaveChangesAsync(call.Token);
        return Reply("sent");
    }

    private async Task<IResult> ConfirmEmailAsync(ManagementCall call)
    {
        var id = Id(call);
        var body = await ManagementJson.ReadAsync<CodeRequest>(call.Http);
        if (body is null || body.Code is not { Length: > 0 and <= 16 } || !AuthManagementModule.TryRequiredAddress(body.PlayerAddress, out var address)) return Results.BadRequest();
        var db = call.Services.GetRequiredService<AuthDbContext>();
        if (!await db.Accounts.AnyAsync(a => a.Id == id, call.Token)) return ManagementJson.NotFound("account-not-found");
        if (!await WithinCapsAsync(call, "confirm", id.ToString("N"))) return Reply("too-many-attempts");
        if (!await RedeemAsync(call, db, id, AccountCode.ConfirmEmail, body.Code, address)) return Reply("invalid-code");
        await db.Accounts.Where(a => a.Id == id).ExecuteUpdateAsync(s => s.SetProperty(a => a.EmailConfirmed, true), call.Token);
        Event(db, id, "email-confirmed");
        await db.SaveChangesAsync(call.Token);
        return Reply("confirmed");
    }

    // ---- the view ----

    private async Task<IResult> OwnAsync(ManagementCall call)
    {
        var id = Id(call);
        var a = await call.Services.GetRequiredService<AuthDbContext>().Accounts.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, call.Token);
        if (a is null) return ManagementJson.NotFound("account-not-found");
        var now = _time.GetUtcNow().UtcDateTime;
        var history = await call.Services.GetRequiredService<ISanctionService>().HistoryAsync(id, call.Token);
        // what the owner sees of a sanction: the kind, the reason written for the player, the dates; never who gave it
        var active = history.Where(s => s.RevokedAt is null && s.StartsAt <= now && (s.EndsAt is null || now < s.EndsAt))
            .Select(s => new PlayerSanctionView(s.Id, s.Kind switch { SanctionKind.SUSPEND => "suspend", SanctionKind.BAN => "ban", _ => "mute" },
                s.Reason, DateTime.SpecifyKind(s.StartsAt, DateTimeKind.Utc), s.EndsAt is { } e ? DateTime.SpecifyKind(e, DateTimeKind.Utc) : null));
        return Results.Json(new OwnAccount(a.Id, a.Username, AuthManagementModule.Mask(a.Email), a.EmailConfirmed, DateTime.SpecifyKind(a.CreatedAt, DateTimeKind.Utc),
            a.DeletionDueAt is { } d ? DateTime.SpecifyKind(d, DateTimeKind.Utc) : null, [.. active]), ManagementJson.Strict);
    }

    private static DateTime Utc(DateTime t) => DateTime.SpecifyKind(t, DateTimeKind.Utc);

    /// <summary>The last logins of the account, newest first, at most <c>max</c> (1 to 100, 50 by default); the owner and the staff see the same</summary>
    internal static async Task<IResult> LoginsAsync(ManagementCall call)
    {
        var q = call.Http.Request.Query;
        if (q.ContainsKey("max") && !int.TryParse(q["max"], out _)) return Results.BadRequest();
        var max = Math.Clamp(int.TryParse(q["max"], out var n) ? n : 50, 1, 100);
        var id = Id(call);
        var db = call.Services.GetRequiredService<AuthDbContext>();
        if (!await db.Accounts.AnyAsync(x => x.Id == id, call.Token)) return ManagementJson.NotFound("account-not-found");
        var rows = await db.AccountLogins.AsNoTracking().Where(x => x.AccountId == id).OrderByDescending(x => x.At).Take(max)
            .Select(x => new { x.At, x.Succeeded }).ToListAsync(call.Token);
        return Results.Json(rows.Select(r => new OwnLogin(Utc(r.At), r.Succeeded ? "ok" : "wrong-password")), ManagementJson.Strict);
    }

    /// <summary>
    /// Only with the password of the account, checked here: whoever holds the site process cannot collect the emails with the ids it knows. The
    /// owner sees among the events that it was done.
    /// </summary>
    private async Task<IResult> PersonalDataAsync(ManagementCall call)
    {
        var (refusal, a) = await ProveAsync(call, "personal-data");
        if (a is null) return refusal!;
        var id = a.Id;
        var db = call.Services.GetRequiredService<AuthDbContext>();
        Event(db, id, "personal-data-read");
        await db.SaveChangesAsync(call.Token);
        var now = _time.GetUtcNow().UtcDateTime;
        var logins = await db.AccountLogins.AsNoTracking().Where(x => x.AccountId == id).OrderByDescending(x => x.At).Take(100)
            .Select(x => new { x.At, x.Succeeded }).ToListAsync(call.Token);
        var lastLogin = await db.AccountLogins.AsNoTracking().Where(x => x.AccountId == id && x.Succeeded).MaxAsync(x => (DateTime?)x.At, call.Token);
        var events = await db.AccountEvents.AsNoTracking().Where(x => x.AccountId == id).OrderByDescending(x => x.At).Take(100)
            .Select(x => new { x.Kind, x.At }).ToListAsync(call.Token);
        var history = await call.Services.GetRequiredService<ISanctionService>().HistoryAsync(id, call.Token);
        var active = history.Where(s => s.RevokedAt is null && s.StartsAt <= now && (s.EndsAt is null || now < s.EndsAt))
            .Select(s => new PlayerSanctionView(s.Id, s.Kind switch { SanctionKind.SUSPEND => "suspend", SanctionKind.BAN => "ban", _ => "mute" },
                s.Reason, Utc(s.StartsAt), s.EndsAt is { } e ? Utc(e) : null));
        return Results.Json(new OwnPersonalDataReply("ok", new OwnPersonalData(a.Id, a.Username, a.Email, a.EmailConfirmed, a.Language, Utc(a.CreatedAt),
            lastLogin is { } last ? Utc(last) : null, a.DeletionDueAt is { } d ? Utc(d) : null, [.. active],
            [.. logins.Select(l => new OwnLogin(Utc(l.At), l.Succeeded ? "ok" : "wrong-password"))],
            [.. events.Select(e => new OwnEvent(e.Kind, Utc(e.At)))])), ManagementJson.Strict);
    }

    // ---- the password ----

    /// <summary>
    /// Whether the account is staff, or null when it cannot be told: asked directly in a single process, else from the list the game server
    /// publishes in the shared cache. Whoever gets null refuses (fail closed) and says <c>unavailable</c>, so an operator sees the cause.
    /// </summary>
    private static async Task<bool?> StaffAsync(ManagementCall call, Guid account)
    {
        var staff = call.Services.GetService<IStaffAccounts>() ?? call.Services.GetRequiredService<CacheStaffAccounts>();
        var answer = await staff.IsStaffAsync(account, call.Token);
        if (answer is null)
            call.Services.GetRequiredService<ILoggerFactory>().CreateLogger("Pallasite.Auth.Management")
                .LogWarning("The list of staff accounts is missing or expired: password changes and resets through the site are refused until the game server publishes it");
        return answer;
    }

    /// <summary>The same steps after the proof, whatever the proof was: new hash, event, the unused login token and any open session go, the owner is told</summary>
    private async Task<IResult> SetPasswordAsync(ManagementCall call, AuthDbContext db, Account account, string newPassword, string? language, string kind)
    {
        if (await HashAsync(call, newPassword) is not { } hash) return Results.StatusCode(StatusCodes.Status429TooManyRequests);
        var now = _time.GetUtcNow().UtcDateTime;
        await db.Accounts.Where(a => a.Id == account.Id).ExecuteUpdateAsync(s => s.SetProperty(a => a.Password, hash).SetProperty(a => a.UpdatedAt, now), call.Token);
        Event(db, account.Id, kind);
        if (EmailAvailable) AccountCodes.Mail(db, EmailTexts.PasswordChanged(account.Email, Lang(language ?? account.Language)), now);
        await db.SaveChangesAsync(call.Token);
        var shared = call.Services.GetRequiredService<ICacheManager>().Shared;
        await shared.DelAsync($"account:token:{account.Id}"); // a login token that was not used yet stops working
        await shared.PublishAsync("account:drop-connection", account.Id); // and so does a session that is open
        return Reply("changed", kind == "password-reset" ? account.Id : null); // after a reset the site closes that account's sessions on its side
    }

    private async Task<IResult> ChangePasswordAsync(ManagementCall call)
    {
        var id = Id(call);
        var body = await ManagementJson.ReadAsync<ChangePasswordRequest>(call.Http);
        if (body is null || !AuthManagementModule.TryRequiredAddress(body.PlayerAddress, out var address) || string.IsNullOrEmpty(body.OldPassword) ||
            body.OldPassword.Length > 72 || !PasswordOk(body.NewPassword))
            return Results.BadRequest();
        var db = call.Services.GetRequiredService<AuthDbContext>();
        var a = await db.Accounts.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, call.Token);
        if (a is null) return ManagementJson.NotFound("account-not-found");
        if (!await WithinCapsAsync(call, "password", id.ToString("N"))) return Reply("too-many-attempts");
        var proof = await AuthManagementModule.CheckPasswordAsync(call, a.Id, a.Username, a.Password, body.OldPassword, address);
        if (proof == "busy") return Results.StatusCode(StatusCodes.Status429TooManyRequests);
        if (proof != "ok") return Reply(proof == "wrong" ? "wrong-password" : proof);
        // only the owner, who proved the password, is told that the account is staff's: the site cannot use this to find them
        if (await StaffAsync(call, id) is not { } staff) return Reply("unavailable");
        return staff ? Reply("not-allowed") : await SetPasswordAsync(call, db, a, body.NewPassword, body.Language, "password-changed");
    }

    /// <summary>
    /// The request only stores the identifier it was given: finding the account, the caps per account, the code and the email happen after the
    /// answer, in the outbox worker, so the work (and the answer) is the same for any name. Counters per address come first; the one for the
    /// whole credential does not block, it raises an alert in the log.
    /// </summary>
    private async Task<IResult> ForgotPasswordAsync(ManagementCall call)
    {
        var body = await ManagementJson.ReadAsync<ForgotPasswordRequest>(call.Http);
        if (body is null || !AuthManagementModule.TryRequiredAddress(body.PlayerAddress, out var address) || string.IsNullOrWhiteSpace(body.Identifier) || body.Identifier.Length > 100)
            return Results.BadRequest();
        if (!EmailAvailable) return Reply("email-unavailable");
        if (await StaffAsync(call, Guid.Empty) is null) return Reply("unavailable"); // the same for every identifier: nothing to learn from it
        var shared = call.Services.GetRequiredService<ICacheManager>().Shared;
        if (await CountWindow.CountAsync(shared, "site-cap:forgot-address:" + LoginFailures.IpKey(address), TimeSpan.FromHours(1), _time.GetUtcNow()) > PerAccountPerHour) return Reply("too-many-attempts");
        if (await CountWindow.CountAsync(shared, "site-cap:forgot:all", TimeSpan.FromHours(1), _time.GetUtcNow()) == PerCredentialPerHour + 1)
            call.Services.GetRequiredService<ILoggerFactory>().CreateLogger("Pallasite.Auth.Management")
                .LogWarning("The site asked for more than {Cap} password recoveries in an hour: check it (requests are still taken)", PerCredentialPerHour);
        var db = call.Services.GetRequiredService<AuthDbContext>();
        if (await db.PasswordResetRequests.CountAsync(call.Token) >= MaxWaitingResets) return Reply("too-many-attempts"); // the worker is behind
        db.PasswordResetRequests.Add(new PasswordResetRequest
        {
            Id = Guid.NewGuid(), Identifier = body.Identifier.Trim(), Language = body.Language is "pt" or "en" ? body.Language : "", CreatedAt = _time.GetUtcNow().UtcDateTime,
        });
        await db.SaveChangesAsync(call.Token);
        return Reply("accepted");
    }

    private async Task<IResult> ResetPasswordAsync(ManagementCall call)
    {
        var body = await ManagementJson.ReadAsync<ResetPasswordRequest>(call.Http);
        if (body is null || !AuthManagementModule.TryRequiredAddress(body.PlayerAddress, out var address) || string.IsNullOrWhiteSpace(body.Identifier) ||
            body.Identifier.Length > 100 || body.Code is not { Length: > 0 and <= 16 } || !PasswordOk(body.NewPassword))
            return Results.BadRequest();
        if (await StaffAsync(call, Guid.Empty) is null) return Reply("unavailable");
        // per address, never per identifier: a stranger must not be able to use up the owner's tries. Each code has its own limits too
        if (await CountWindow.CountAsync(call.Services.GetRequiredService<ICacheManager>().Shared, "site-cap:reset-address:" + LoginFailures.IpKey(address),
                TimeSpan.FromHours(1), _time.GetUtcNow()) > PerAccountPerHour) return Reply("too-many-attempts");
        var db = call.Services.GetRequiredService<AuthDbContext>();
        var a = await AccountCodes.FindAsync(db, body.Identifier, call.Token);
        // not found, staff, wrong, expired, used: the same word
        if (a is null || await StaffAsync(call, a.Id) is not false || !await RedeemAsync(call, db, a.Id, AccountCode.ResetPassword, body.Code, address)) return Reply("invalid-code");
        return await SetPasswordAsync(call, db, a, body.NewPassword, body.Language, "password-reset");
    }

    // ---- deletion: asked and given up with the password ----

    private static async Task<(IResult? Refusal, Account? Account)> ProveAsync(ManagementCall call, string purpose)
    {
        var id = Id(call);
        var body = await ManagementJson.ReadAsync<PasswordProofRequest>(call.Http);
        if (body is null || !AuthManagementModule.TryRequiredAddress(body.PlayerAddress, out var address) || string.IsNullOrEmpty(body.Password) || body.Password.Length > 72)
            return (Results.BadRequest(), null);
        var db = call.Services.GetRequiredService<AuthDbContext>();
        var a = await db.Accounts.FirstOrDefaultAsync(x => x.Id == id, call.Token);
        if (a is null) return (ManagementJson.NotFound("account-not-found"), null);
        if (!await WithinCapsAsync(call, purpose, id.ToString("N"))) return (Reply("too-many-attempts"), null);
        var proof = await AuthManagementModule.CheckPasswordAsync(call, a.Id, a.Username, a.Password, body.Password, address);
        if (proof == "busy") return (Results.StatusCode(StatusCodes.Status429TooManyRequests), null);
        return proof == "ok" ? (null, a) : (Reply(proof == "wrong" ? "wrong-password" : proof), null);
    }

    private async Task<IResult> RequestDeletionAsync(ManagementCall call)
    {
        var (refusal, a) = await ProveAsync(call, "deletion");
        if (a is null) return refusal!;
        var db = call.Services.GetRequiredService<AuthDbContext>();
        if (a.DeletionDueAt is null)
        {
            a.DeletionDueAt = _time.GetUtcNow().UtcDateTime.AddDays(DeletionDays); // asking again does not move it
            Event(db, a.Id, "deletion-requested");
            await db.SaveChangesAsync(call.Token);
            var shared = call.Services.GetRequiredService<ICacheManager>().Shared; // the game is closed to it from now on: open sessions go
            await shared.DelAsync($"account:token:{a.Id}");
            await shared.PublishAsync("account:drop-connection", a.Id);
        }

        return Reply("scheduled", null, DateTime.SpecifyKind(a.DeletionDueAt.Value, DateTimeKind.Utc));
    }

    /// <summary>Giving up works for as long as the erasure has not taken the account, also after the 30 days</summary>
    private async Task<IResult> CancelDeletionAsync(ManagementCall call)
    {
        var (refusal, a) = await ProveAsync(call, "deletion-cancel");
        if (a is null) return refusal!;
        // the erasure took the account (or started and was cut: the claim is only released when the account is kept): it is not given back
        if (a.DeletionClaimedUntil is not null) return Reply("deletion-claimed");
        if (a.DeletionDueAt is not null)
        {
            var db = call.Services.GetRequiredService<AuthDbContext>();
            var result = await TryCancelAsync(db, a.Id, call.Token);
            if (result == CancelResult.Claimed) return Reply("deletion-claimed");
            if (result == CancelResult.Cancelled)
            {
                Event(db, a.Id, "deletion-cancelled");
                await db.SaveChangesAsync(call.Token);
            }
        }

        return Reply("cancelled");
    }

    internal enum CancelResult { Cancelled, Nothing, Claimed }

    /// <summary>One conditional update: a claim taken after the account was read is not overridden, and a request that is already gone (cancelled by another call) changes nothing and is not written twice</summary>
    internal static async Task<CancelResult> TryCancelAsync(AuthDbContext db, Guid id, CancellationToken token)
    {
        var changed = await db.Accounts.Where(x => x.Id == id && x.DeletionClaimedUntil == null && x.DeletionDueAt != null)
            .ExecuteUpdateAsync(x => x.SetProperty(a => a.DeletionDueAt, (DateTime?)null), token);
        if (changed == 1) return CancelResult.Cancelled;
        return await db.Accounts.AnyAsync(x => x.Id == id && x.DeletionClaimedUntil != null, token) ? CancelResult.Claimed : CancelResult.Nothing;
    }
}
