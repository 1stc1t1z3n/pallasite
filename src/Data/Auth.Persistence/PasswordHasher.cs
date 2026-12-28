using Pallasite.API;
using Pallasite.API.Core.Models;

namespace Pallasite.Auth.Persistence;

public class PasswordHasher : IPasswordHasher
{
    /// <summary>The cost of every password hash of the server</summary>
    public const int Cost = 11;

    /// <summary>
    /// What a password is checked against when there is no account of that name: the same work as for one that there is.
    /// Nobody knows its password
    /// </summary>
    public static readonly string NobodysHash = BCrypt.Net.BCrypt.HashPassword(Guid.NewGuid().ToString("N"), Cost);

    public string HashPassword(AccountData account, string password)
    {
        return BCrypt.Net.BCrypt.HashPassword(password, Cost);
    }

    public bool VerifyHash(string hash, string password)
    {
        return BCrypt.Net.BCrypt.Verify(password, hash);
    }
}