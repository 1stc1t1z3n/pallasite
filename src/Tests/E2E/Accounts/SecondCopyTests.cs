using System.Net;
using System.Net.Sockets;
using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Pallasite;
using Pallasite.Single;
using Xunit;

namespace E2E;

/// <summary>A second server on a port that is taken: one line, exit code 78, and nothing written to the database</summary>
public sealed class SecondCopyTests
{
    [Theory]
    [InlineData(HostingOptions.MODE_AUTH)]
    [InlineData(HostingOptions.MODE_GAME)]
    public async Task APortThatIsTaken_EndsTheStart_BeforeTheDatabaseAsync(string mode)
    {
        var ct = TestContext.Current.CancellationToken;
        using var other = new TcpListener(IPAddress.Loopback, 0);
        other.Start();
        var taken = (ushort)((IPEndPoint)other.LocalEndpoint).Port;
        var folder = Directory.CreateTempSubdirectory("second-copy").FullName;
        try
        {
            var builder = SingleHost.CreateBuilder(["--environment=Development", "--Serilog:MinimumLevel:Default=Fatal"]);
            builder.Environment.ContentRootPath = folder;
            foreach (var m in new[] { HostingOptions.MODE_AUTH, HostingOptions.MODE_GAME })
                builder.Services.Configure<HostingOptions>(m, o => o.Port = m == mode ? taken : (ushort)0);
            using var host = builder.Build();

            (await SingleHost.RunAsync(host).WaitAsync(TimeSpan.FromSeconds(30), ct)).Should().Be(ServerStartException.ExitCode);

            File.Exists(Path.Combine(folder, "database.db")).Should().BeFalse("the database is not touched");
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }
}
