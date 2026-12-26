using AwesomeAssertions;
using Pallasite.HeadlessClient;
using Pallasite.Single;
using Xunit;

namespace E2E;

public sealed class CreateAccountCommandTests(TestServer server) : IClassFixture<TestServer>
{
    [Fact]
    public async Task AnAccountOfTheCommand_LogsIn_AndBadInputMakesNoneAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var output = new StringWriter();

        (await CreateAccountCommand.CreateAsync(server.Services, "with space", "secret99", output)).Should().Be(1);
        (await CreateAccountCommand.CreateAsync(server.Services, "comando", new string('x', 17), output)).Should().Be(1);
        (await CreateAccountCommand.CreateAsync(server.Services, "comando", "secret99", output)).Should().Be(0);
        (await CreateAccountCommand.CreateAsync(server.Services, "comando", "other999", output)).Should().Be(1);

        (await CreateAccountCommand.AskAndCreateAsync(server.Services, null, new StringReader("piped\nsecret99\nsecret98\n"), output)).Should().Be(1);
        (await CreateAccountCommand.AskAndCreateAsync(server.Services, null, new StringReader("piped\nsecret99\nsecret99\n"), output)).Should().Be(0);

        await using var bot = await HeadlessClient.ConnectAsync(server.Auth, server.Game, "comando", "secret99", cancellationToken: ct);
        bot.Characters.Should().NotBeNull();
    }
}
