using AwesomeAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Pallasite;
using Pallasite.Auth.Extensions;
using Xunit;

namespace Auth.Tests;

public class HostAddressTests
{
    [Theory]
    [InlineData("Hosting:IpAddress", "localhost")]
    [InlineData("Hosting:AdvertisedIpAddress", "play.example.org")]
    public void AHostNameWhereAnAddressGoesIsRefused(string key, string value)
    {
        var settings = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { [key] = value }).Build();
        using var services = new ServiceCollection().AddSingleton<IConfiguration>(settings).AddLogging().AddAuthServices().BuildServiceProvider();

        var read = () => services.GetRequiredService<IOptionsMonitor<HostingOptions>>().Get(HostingOptions.MODE_AUTH);

        read.Should().Throw<OptionsValidationException>().Which.Failures.Should().Equal($"{key} is an IP address, not a host name");
    }
}
