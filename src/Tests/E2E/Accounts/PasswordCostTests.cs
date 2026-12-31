using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.Auth;
using Pallasite.Auth.Persistence;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

public sealed class PasswordCostTests(TestServer server) : IClassFixture<TestServer>
{
    [Theory]
    [InlineData("menor", 4)]
    [InlineData("maior", 12)]
    public async Task AGoodLogin_WritesAHashOfAnotherCostAnewAsync(string username, int cost)
    {
        var ct = TestContext.Current.CancellationToken;
        var old = await CreateAsync(username, cost);

        var wrong = () => LoginAsync(username, "errada", ct);
        await wrong.Should().ThrowAsync<InvalidOperationException>();
        (await HashOfAsync(username)).Should().Be(old, "a wrong password changes nothing");
        await LoginAsync(username, TestServer.Password, ct);

        var now = await HashOfAsync(username);
        for (var i = 0; i < 100 && now == old; i++)
        {
            await Task.Delay(100, ct); // written after the answer
            now = await HashOfAsync(username);
        }

        now.Should().StartWith($"$2a${PasswordHasher.Cost}$");
        BCrypt.Net.BCrypt.Verify(TestServer.Password, now).Should().BeTrue("it is the same password");
    }

    [Fact]
    public async Task APasswordChangedMeanwhile_IsNotOverwrittenAsync()
    {
        var checkedAgainst = await CreateAsync("trocou", 4);
        var changed = BCrypt.Net.BCrypt.HashPassword("outra-palavra", 4);
        await SetHashAsync("trocou", changed);

        await server.Services.GetRequiredService<PasswordRehash>()
            .RehashAsync(await IdOfAsync("trocou"), checkedAgainst, TestServer.Password);

        (await HashOfAsync("trocou")).Should().Be(changed);
    }

    private async Task<string> CreateAsync(string username, int cost)
    {
        await server.CreateAccountAsync(username);
        var hash = BCrypt.Net.BCrypt.HashPassword(TestServer.Password, cost);
        await SetHashAsync(username, hash);
        return hash;
    }

    private async Task LoginAsync(string username, string password, CancellationToken cancellationToken)
    {
        await using var bot = await HeadlessClient.ConnectAsync(server.Auth, server.Game, username, password, cancellationToken: cancellationToken);
    }

    private async Task SetHashAsync(string username, string hash)
    {
        using var scope = server.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<AuthDbContext>().Accounts.Where(a => a.Username == username)
            .ExecuteUpdateAsync(s => s.SetProperty(a => a.Password, hash));
    }

    private async Task<string> HashOfAsync(string username)
    {
        using var scope = server.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<AuthDbContext>().Accounts.Where(a => a.Username == username)
            .Select(a => a.Password).SingleAsync();
    }

    private async Task<Guid> IdOfAsync(string username)
    {
        using var scope = server.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<AuthDbContext>().Accounts.Where(a => a.Username == username)
            .Select(a => a.Id).SingleAsync();
    }
}
