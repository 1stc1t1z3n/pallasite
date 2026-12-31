using Pallasite.API.Core.Models;

namespace Pallasite.API;

public interface IPasswordHasher
{
    string HashPassword(AccountData account, string password);
    bool VerifyHash(string hash, string password);
}