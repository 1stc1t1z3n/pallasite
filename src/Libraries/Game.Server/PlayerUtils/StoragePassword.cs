using System.Security.Cryptography;
using System.Text;

namespace Pallasite.Game.PlayerUtils;

/// <summary>
/// The password of a storage (S2-60). A new storage has the default one; the player sets another with the client's
/// own dialog. Stored as a salted PBKDF2 hash (never in clear, never in a log), compared in constant time. Hashing is
/// slow on purpose: callers run it off the tick (<see cref="HashAsync"/>, <see cref="VerifyAsync"/>).
/// </summary>
internal static class StoragePassword
{
    /// <summary>The password of a storage nobody has set one for, as in the original</summary>
    internal const string Default = "000000";

    /// <summary>The longest password: what the client's dialog takes</summary>
    internal const int MaxLength = 6;

    private const int SaltBytes = 16, HashBytes = 32, Iterations = 50_000;
    private const string Prefix = "p1$";

    /// <summary>1 to <see cref="MaxLength"/> printable characters, no spaces (the chat line separates the words by spaces)</summary>
    internal static bool IsValid(string? password) =>
        password is { Length: >= 1 and <= MaxLength } && password.All(c => c is > ' ' and < (char)127);

    internal static Task<string> HashAsync(string password) => Task.Run(() => Hash(password));

    internal static Task<bool> VerifyAsync(string? hash, string password) => Task.Run(() => Verify(hash, password));

    internal static string Hash(string password)
    {
        var salt = RandomNumberGenerator.GetBytes(SaltBytes);
        var hash = Derive(password, salt);
        return Prefix + Convert.ToBase64String(salt) + "$" + Convert.ToBase64String(hash);
    }

    /// <summary>A null hash is the default password</summary>
    internal static bool Verify(string? hash, string password)
    {
        if (hash is null)
        {
            return CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(password),
                Encoding.UTF8.GetBytes(Default));
        }

        var parts = hash.Split('$');
        if (parts.Length != 3 || parts[0] + "$" != Prefix) return false;
        try
        {
            var salt = Convert.FromBase64String(parts[1]);
            var expected = Convert.FromBase64String(parts[2]);
            return CryptographicOperations.FixedTimeEquals(Derive(password, salt), expected);
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private static byte[] Derive(string password, byte[] salt) =>
        Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(password), salt, Iterations, HashAlgorithmName.SHA256, HashBytes);
}
