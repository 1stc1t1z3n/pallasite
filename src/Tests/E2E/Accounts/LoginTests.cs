using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API.Game.World;
using Pallasite.Auth.Persistence;
using Pallasite.Game.Persistence;
using Xunit;

namespace E2E;

public sealed class LoginTests(TestServer server) : IClassFixture<TestServer>
{
    /// <summary>A login is timed with 10 s: the test accounts must not spend it on the password, see <see cref="TestPasswords"/></summary>
    [Fact]
    public async Task ATestAccount_HasTheCheapestPasswordHashAsync()
    {
        await server.CreateAccountAsync("barato");

        using var scope = server.Services.CreateScope();
        var account = await scope.ServiceProvider.GetRequiredService<IAccountManager>().FindByNameAsync("barato");
        account!.Password.Should().StartWith("$2a$04$");
    }

    [Fact]
    public async Task FullLogin_NewCharacterIsInWorldAndDatabaseAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        TestContext.Current.TestOutputHelper?.WriteLine($"server started in {server.StartupTime.TotalMilliseconds:0} ms");

        var (bot, character) = await server.EnterGameAsync("lusitano", "Viriato", ct);
        await using var _ = bot;

        // PID 1 is the seeded GM "Admin"; the bot must be a normal player
        character.Id.Should().BeGreaterThan(1);

        var world = server.Services.GetRequiredService<IWorld>();
        var player = world.GetPlayerByPid(character.Id);
        player.Should().NotBeNull();
        player.Name.Should().Be("Viriato");
        // the entity joins the map itself on the next tick (Map._pendingSpawns), so check where it spawns
        world.GetMapAt((uint)player.PositionX, (uint)player.PositionY)!.Name.Should().Be(TestServer.MapName);

        using var scope = server.Services.CreateScope();
        var account = await scope.ServiceProvider.GetRequiredService<IAccountManager>().FindByNameAsync("lusitano");
        var row = await scope.ServiceProvider.GetRequiredService<GameDbContext>().Players.AsNoTracking()
            .SingleAsync(p => p.Id == character.Id, ct);
        row.Name.Should().Be("Viriato");
        row.AccountId.Should().Be(account!.Id);
    }
}
