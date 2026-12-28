using AwesomeAssertions;
using Pallasite.API.Core.Models;
using Pallasite.Auth.Persistence;
using Xunit;

namespace Data.Auth.Tests;

public sealed class PasswordHasherTests
{
    /// <summary>The E2E server hashes its accounts at the lowest cost, so only this test holds the server to its own</summary>
    [Fact]
    public void TheServersHash_HasItsCost()
    {
        var account = new AccountData { Username = "a", Email = "a@b.test", DeleteCode = "1234567", Password = "" };

        new PasswordHasher().HashPassword(account, "segredo").Should().StartWith("$2a$11$");
    }
}
