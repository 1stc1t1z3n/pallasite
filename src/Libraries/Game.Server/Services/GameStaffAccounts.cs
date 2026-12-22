using Microsoft.EntityFrameworkCore;
using Pallasite.API;
using Pallasite.Game.Persistence;

namespace Pallasite.Game.Services;

public sealed class GameStaffAccounts(GameDbContext db) : IStaffAccounts
{
    public async Task<bool?> IsStaffAsync(Guid accountId, CancellationToken token = default) =>
        await db.PermissionUsers.AsNoTracking().AnyAsync(x => x.Player.AccountId == accountId, token);
}
