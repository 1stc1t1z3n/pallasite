using System.Net;
using System.Net.Sockets;
using AwesomeAssertions;
using Pallasite;
using Xunit;

namespace Core.Tests;

public class ServerStartExceptionTests
{
    [Fact]
    public async Task RefusedOptionsEndWithTheExitCodeAsync()
    {
        var code = await ServerStartException.RunAsync(() => throw new Microsoft.Extensions.Options.OptionsValidationException("Game", typeof(object), ["job:0:StartHp is 1 to 2"]));

        code.Should().Be(ServerStartException.ExitCode);
    }

    [Theory]
    [InlineData(SocketError.AddressAlreadyInUse, true)]
    [InlineData(SocketError.AccessDenied, false)]
    [InlineData(SocketError.AddressNotAvailable, false)]
    public void OnlyAPortInUse_AsksAboutASecondServer(SocketError error, bool asks)
    {
        var cause = new SocketException((int)error);
        var refused = ServerStartException.PortNotFree(IPAddress.Loopback, 11002, cause);
        var message = refused.Message;

        refused.InnerException.Should().BeSameAs(cause, "who tries again asks it which error it was");

        message.Should().Contain("11002").And.Contain(new SocketException((int)error).Message);
        message.Contains("already running", StringComparison.Ordinal).Should().Be(asks);
    }
}
