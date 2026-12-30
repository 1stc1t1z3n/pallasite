using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Pallasite.Auth.Persistence;
using Pallasite.Auth.Persistence.Entities;
using Pallasite.Game.Persistence;
using Pallasite.Game.Persistence.Entities;
using Pallasite.Single;
using Xunit;

namespace E2E;

/// <summary>
/// The starts of the single process in Production: the seeded account admin and its character lose what is public, and
/// an owner who set his own password keeps both
/// </summary>
public class SeedAccountStartTests
{
    [Fact]
    public async Task ProductionStarts_LeaveAloneAnAdminWithItsOwnPasswordAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var folder = Directory.CreateTempSubdirectory("pallasite-seed-").FullName;
        try
        {
            var builder = SingleHost.CreateBuilder(["--environment=Production", "--Serilog:MinimumLevel:Default=Fatal"]);
            builder.Environment.ContentRootPath = folder;
            using var host = builder.Build();
            await SingleHost.MigrateAsync(host.Services, ct);
            (await StateAsync(host.Services, ct)).Should().Be((true, false), "locked and no GM");

            using (var scope = host.Services.CreateScope())
            {
                var accounts = scope.ServiceProvider.GetRequiredService<AuthDbContext>();
                var own = BCrypt.Net.BCrypt.HashPassword("of-the-owner", 4);
                await accounts.Accounts.Where(x => x.Id == Account.SeedAccountId)
                    .ExecuteUpdateAsync(s => s.SetProperty(x => x.Password, own), ct);
                var game = scope.ServiceProvider.GetRequiredService<GameDbContext>();
                game.PermissionUsers.Add(new PermUser { PlayerId = PermUser.SeedOperatorPlayerId, GroupId = PermGroup.OperatorGroup });
                await game.SaveChangesAsync(ct);
            }

            for (var start = 0; start < 2; start++)
            {
                await SingleHost.MigrateAsync(host.Services, ct);
                (await StateAsync(host.Services, ct)).Should().Be((false, true), "his password and his GM stay");
            }
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            Directory.Delete(folder, recursive: true);
        }
    }

    private static async Task<(bool Nobodys, bool Operator)> StateAsync(IServiceProvider services, CancellationToken ct)
    {
        using var scope = services.CreateScope();
        return (await scope.ServiceProvider.GetRequiredService<AuthDbContext>().HasNobodysPasswordAsync(ct),
            await scope.ServiceProvider.GetRequiredService<GameDbContext>().PermissionUsers
                .AnyAsync(x => x.PlayerId == PermUser.SeedOperatorPlayerId && x.GroupId == PermGroup.OperatorGroup, ct));
    }
}
