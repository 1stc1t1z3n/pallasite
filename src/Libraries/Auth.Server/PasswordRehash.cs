using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Pallasite.Auth.Persistence;

namespace Pallasite.Auth;

/// <summary>
/// A hash of another cost than <see cref="PasswordHasher.Cost"/> is written anew when its password is shown to be right:
/// after the answer, in its turn (<see cref="PasswordChecks"/>). With no place for it, the next login does it
/// </summary>
public sealed class PasswordRehash(PasswordChecks checks, IServiceScopeFactory scopes, ILogger<PasswordRehash> logger)
{
    /// <summary><see cref="RehashAsync"/> without waiting for it</summary>
    public void Later(Guid accountId, string hash, string password)
    {
        ArgumentNullException.ThrowIfNull(hash);
        if (!HasTheCost(hash)) _ = RehashAsync(accountId, hash, password);
    }

    /// <param name="hash">The one that <paramref name="password"/> was checked against: one changed meanwhile stays</param>
    public async Task RehashAsync(Guid accountId, string hash, string password)
    {
        try
        {
            var anew = "";
            if (await checks.RunAsync(() => anew = BCrypt.Net.BCrypt.HashPassword(password, PasswordHasher.Cost), site: true) != PasswordTurn.Done) return;
            await using var scope = scopes.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<AuthDbContext>().Accounts.Where(a => a.Id == accountId && a.Password == hash)
                .ExecuteUpdateAsync(s => s.SetProperty(a => a.Password, anew));
        }
        catch (Exception e)
        {
            logger.LogWarning(e, "The password hash of account {AccountId} was not written anew", accountId);
        }
    }

    private static bool HasTheCost(string hash) => hash.Split('$') is [_, _, var cost, _] && int.TryParse(cost, out var n) && n == PasswordHasher.Cost;
}
