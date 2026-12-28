using System.Net.Mail;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Pallasite.Auth.Email;
using Pallasite.Auth.Persistence;
using Pallasite.Auth.Persistence.Entities;

namespace Pallasite.Auth;

/// <summary>The one-time codes and the lookups the module of the site and the outbox worker share</summary>
internal static class AccountCodes
{
    /// <summary>
    /// The key of the stored codes: <c>Auth:CodeKey</c>, a secret of the login server alone, else one derived from <c>Auth:Credential</c> for this
    /// use only; null when it has neither. A value that is not usable throws
    /// </summary>
    public static byte[]? Key(IConfiguration configuration) =>
        ServiceCredential.Read(configuration, "CodeKey") is { } own ? Encoding.UTF8.GetBytes(own)
        : ServiceCredential.Read(configuration) is { } shared ? HMACSHA256.HashData(Encoding.UTF8.GetBytes(shared), "pallasite:account-code-key"u8)
        : null;

    /// <summary>
    /// What is stored of a code. Keyed (<see cref="Key"/>) so that eight digits cannot be tried one by one against a copy of the table; a change
    /// of the key ends the codes that are waiting
    /// </summary>
    public static string Hash(byte[]? key, Guid account, short purpose, string code)
    {
        var data = Encoding.UTF8.GetBytes($"{account:N}:{purpose}:{code}");
        return Convert.ToHexString(key is null ? SHA256.HashData(data) : HMACSHA256.HashData(key, data));
    }

    /// <summary>A new code replaces the unused ones of the same purpose; the caller saves (the row goes in the same unit as the email)</summary>
    public static string Issue(AuthDbContext db, byte[]? key, Guid account, short purpose, TimeSpan life, DateTime now)
    {
        var code = RandomNumberGenerator.GetInt32(100_000_000).ToString("D8", System.Globalization.CultureInfo.InvariantCulture);
        db.AccountCodes.RemoveRange(db.AccountCodes.Where(x => x.AccountId == account && x.Purpose == purpose && x.UsedAt == null));
        db.AccountCodes.Add(new AccountCode
        {
            Id = Guid.NewGuid(), AccountId = account, Purpose = purpose, CodeHash = Hash(key, account, purpose, code), CreatedAt = now, ExpiresAt = now + life,
        });
        return code;
    }

    public static void Mail(AuthDbContext db, EmailMessage message, DateTime now, DateTime? expires = null) =>
        db.EmailOutbox.Add(new EmailOutboxEntry
        {
            Id = Guid.NewGuid(), Recipient = message.To, Subject = message.Subject, Body = message.Body, CreatedAt = now, NextAttemptAt = now, ExpiresAt = expires,
        });

    public static async Task<Account?> FindAsync(AuthDbContext db, string identifier, CancellationToken token)
    {
        var text = identifier.Trim().ToLowerInvariant();
#pragma warning disable CA1862 // EF translates ToLower, not Equals with a comparison
        return text.Contains('@') ? await db.Accounts.AsNoTracking().FirstOrDefaultAsync(a => a.Email.ToLower() == text, token)
            : await db.Accounts.AsNoTracking().FirstOrDefaultAsync(a => a.Username.ToLower() == text, token);
#pragma warning restore CA1862
    }

    /// <summary>An address a mail can be sent to, written exactly as it parses: accounts made in the game may hold any text as their email</summary>
    public static bool IsAddress(string? text) => text is { Length: > 0 and <= 100 } && MailAddress.TryCreate(text, out var parsed) && parsed.Address == text;
}
