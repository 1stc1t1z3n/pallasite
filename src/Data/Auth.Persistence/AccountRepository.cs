using Microsoft.EntityFrameworkCore;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.Auth.Persistence.Entities;
using Pallasite.Auth.Persistence.Extensions;

namespace Pallasite.Auth.Persistence;

public class AccountRepository : IAccountRepository
{
    private readonly AuthDbContext _db;

    public AccountRepository(AuthDbContext db)
    {
        _db = db;
    }

    public async Task<AccountData?> FindByNameAsync(string userName)
    {
        return await _db.Accounts
            .AsNoTracking()
            .Where(x => x.Username == userName)
            .SelectAccountData()
            .FirstOrDefaultAsync();
    }

    public async Task<AccountData?> FindByIdAsync(Guid id)
    {
        return await _db.Accounts
            .AsNoTracking()
            .Where(x => x.Id == id)
            .SelectAccountData()
            .FirstOrDefaultAsync();
    }

    public async Task<AccountData> CreateAsync(AccountData account)
    {
        ArgumentNullException.ThrowIfNull(account);
        var entity = new Account
        {
            Email = account.Email,
            Username = account.Username,
            Password = account.Password,
            Status = account.Status,
            CreatedAt = account.CreatedAt,
            UpdatedAt = account.UpdatedAt,
            DeleteCode = account.DeleteCode,
        };
#pragma warning disable VSTHRD103 // use async overload - no because efcore
        _db.Accounts.Add(entity);
#pragma warning restore VSTHRD103
        try
        {
            await _db.SaveChangesAsync();
        }
        catch (DbUpdateException e) when (AccountNames.Violates(e))
        {
            _db.Entry(entity).State = EntityState.Detached;
            throw new AccountNameTakenException(account.Username);
        }
        catch (DbUpdateException e) when (AccountNames.Violates(e, AccountNames.EMAIL_INDEX))
        {
            _db.Entry(entity).State = EntityState.Detached;
            throw new AccountEmailTakenException();
        }

        await _db.Entry(entity).Reference(x => x.AccountStatus).LoadAsync();

        return new AccountData
        {
            Id = entity.Id,
            Email = entity.Email,
            Username = entity.Username,
            Password = entity.Password,
            Status = entity.Status,
            CreatedAt = entity.CreatedAt,
            UpdatedAt = entity.UpdatedAt,
            DeleteCode = entity.DeleteCode,
            AccountStatus = new AccountStatusData
            {
                Id = entity.AccountStatus.Id,
                Description = entity.AccountStatus.Description,
                AllowLogin = entity.AccountStatus.AllowLogin,
                ClientStatus = entity.AccountStatus.ClientStatus,
            }
        };
    }
}