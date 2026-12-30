using AwesomeAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Pallasite;
using Pallasite.API.Extensions;
using Xunit;

namespace Core.Tests;

/// <summary>A value that cannot be used stops the start with its key, and never says the value: it may be a secret</summary>
public class RefusedSettingsTests
{
    private sealed class A
    {
        public int Number { get; set; }
    }

    private sealed class B
    {
        public TimeSpan Wait { get; set; }
    }

    private static ServiceProvider Services(Dictionary<string, string?> settings, Action<IServiceCollection> add)
    {
        var services = new ServiceCollection().AddSingleton<IConfiguration>(new ConfigurationBuilder().AddInMemoryCollection(settings).Build());
        add(services);
        return services.BuildServiceProvider();
    }

    [Fact]
    public async Task EveryClassWithAValueThatCannotBeReadHasItsLineAndTheExitCodeAsync()
    {
        await using var services = Services(new() { ["A:Number"] = "hunter2", ["B:Wait"] = "hunter3" }, s =>
        {
            s.AddOptions<A>().BindOptions("A");
            s.AddOptions<A>("again").BindOptions("A");
            s.AddOptions<B>().BindOptions("B");
        });
        var check = () => OptionsExtensions.ReadBoundSettings(services);

        var refused = check.Should().Throw<OptionsValidationException>().Which;

        refused.Failures.Should().Equal("the value at A:Number cannot be read", "the value at B:Wait cannot be read");
        refused.ToString().Should().NotContain("hunter", "the host logs what was thrown");
        (await ServerStartException.RunAsync(() => Task.Run(check))).Should().Be(ServerStartException.ExitCode);
    }
}
