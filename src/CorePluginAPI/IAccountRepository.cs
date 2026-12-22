using Pallasite.API.Core.Models;

namespace Pallasite.API;

public interface IAccountRepository
{
    Task<AccountData?> FindByNameAsync(string name);
    Task<AccountData?> FindByIdAsync(Guid id);
    Task<AccountData> CreateAsync(AccountData account);
}
