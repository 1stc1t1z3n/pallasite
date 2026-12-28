using System.Security.Cryptography;
using System.Text;
using AwesomeAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NSubstitute;
using Pallasite.Auth;
using Pallasite.Auth.Email;
using Xunit;

namespace Auth.Tests;

/// <summary>The key of the stored one-time codes</summary>
public class AccountCodeKeyTests
{
    private static readonly string Credential = new('c', 40), CodeKey = new('k', 40);

    private static IConfiguration Config(params (string Key, string Value)[] values) =>
        new ConfigurationBuilder().AddInMemoryCollection(values.ToDictionary(x => "Auth:" + x.Key, x => (string?)x.Value)).Build();

    [Fact]
    public void TheCodeKeyIsUsed_ElseOneDerivedFromTheCredential_ElseNone()
    {
        AccountCodes.Key(Config(("CodeKey", CodeKey), ("Credential", Credential))).Should().Equal(Encoding.UTF8.GetBytes(CodeKey));
        AccountCodes.Key(Config(("Credential", Credential))).Should()
            .Equal(HMACSHA256.HashData(Encoding.UTF8.GetBytes(Credential), "pallasite:account-code-key"u8));
        AccountCodes.Key(Config()).Should().BeNull();
        FluentActions.Invoking(() => AccountCodes.Key(Config(("CodeKey", "short")))).Should().Throw<InvalidOperationException>()
            .WithMessage("Auth:CodeKey*").Which.Message.Should().NotContain("short");
    }

    [Fact]
    public void TwoKeysGiveTwoHashes_OfTheSameCode()
    {
        var account = Guid.NewGuid();
        string With(byte[]? key) => AccountCodes.Hash(key, account, 1, "12345678");
        var one = AccountCodes.Key(Config(("CodeKey", CodeKey)));
        var other = AccountCodes.Key(Config(("CodeKey", new string('m', 40))));

        With(one).Should().Be(With(one));
        new[] { With(one), With(other), With(null) }.Should().OnlyHaveUniqueItems();
    }

    [Theory]
    [InlineData("Production", null, true)]
    [InlineData("Development", null, false)]
    [InlineData("Production", "Credential", false)]
    [InlineData("Production", "CodeKey", false)]
    public async Task WithoutAKey_TheStartWarns_OutsideDevelopmentAsync(string environment, string? key, bool warns)
    {
        var ct = TestContext.Current.CancellationToken;
        var host = Substitute.For<IHostEnvironment>();
        host.EnvironmentName.Returns(environment);
        var logger = Substitute.For<ILogger<EmailOutboxWorker>>();
        logger.IsEnabled(Arg.Any<LogLevel>()).Returns(true);
        using var worker = new EmailOutboxWorker(Substitute.For<IServiceScopeFactory>(), Substitute.For<IEmailSender>(),
            key is null ? Config() : Config((key, CodeKey)), logger, environment: host);

        await worker.StartAsync(ct);
        await worker.StopAsync(ct);

        logger.ReceivedCalls().Where(c => c.GetMethodInfo().Name == "Log" && c.GetArguments() is [LogLevel.Warning, ..] && c.GetArguments()[2]!.ToString()!.Contains("Auth:CodeKey", StringComparison.Ordinal))
            .Should().HaveCount(warns ? 1 : 0);
    }
}
