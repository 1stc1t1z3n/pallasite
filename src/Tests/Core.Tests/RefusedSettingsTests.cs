using AwesomeAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using Pallasite;
using Pallasite.API.Extensions;
using Pallasite.Extensions;
using Pallasite.Game;
using Pallasite.Game.Extensions;
using Pallasite.Game.PlayerUtils;
using Pallasite.Networking;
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

    private sealed class C
    {
        public Stream? Thing { get; set; }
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

    private static IConfiguration Settings(string key, string value) =>
        new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { [key] = value }).Build();

    private static void RefusesWithoutTheValue(Action read, string said) =>
        read.Should().Throw<Exception>().Which.ToString().Should().Contain(said).And.NotContain("hunter");

    // the binder leaves out what it cannot read inside a list or an array, without a word: these two reads never said a value
    [Theory]
    [InlineData("job:0:StartSp")]
    [InlineData("Game:Channels:0:Port")]
    public void AValueInsideAListIsNeverSaid(string key)
    {
        var settings = Settings(key, "hunter2");

        var thrown = Record.Exception(() =>
        {
            _ = new JobManager(NullLogger<JobManager>.Instance, settings);
            _ = settings.GetSection("Game:Channels").GetSettings<ChannelEntry[]>();
        });

        (thrown?.ToString() ?? "").Should().NotContain("hunter");
    }

    [Fact]
    public async Task ABufferSizeThatCannotBeReadIsRefusedAtTheStartAndSaysNoValueAsync()
    {
        await using var services = Services(new() { ["BufferSize"] = "hunter2" },
            s => s.AddLogging().AddPacketProvider<GamePacketLocationProvider>("game"));
        using var reader = Services(new() { ["BufferSize"] = "hunter2" },
            s => s.AddLogging().AddKeyedSingleton("game", Substitute.For<IPacketManager>()).AddKeyedSingleton<IPacketReader, PacketReader>("game"));

        RefusesWithoutTheValue(() => OptionsExtensions.ReadBoundSettings(services), "the value at BufferSize cannot be read");
        RefusesWithoutTheValue(() => reader.GetRequiredKeyedService<IPacketReader>("game"), "the value at BufferSize cannot be read");
    }

    [Fact]
    public void AnErrorOfAnotherWordingNamesTheSectionOnly() => RefusesWithoutTheValue(
        () => Settings("C:Thing:Name", "hunter2").GetSection("C").BindOptions(new C()), "the value at C cannot be read");

    [Theory]
    [InlineData("10.0.0.1", true)]
    [InlineData("0.0.0.0", true)]
    [InlineData("::1", true)]
    [InlineData("", true)]
    [InlineData("1", false)]
    [InlineData("127.1", false)]
    [InlineData("2130706433", false)]
    [InlineData("010.0.0.1", false)]
    public void AnAddressIsWrittenWhole(string value, bool accepted) => HostingOptions.IsAddress(value).Should().Be(accepted);
}
