using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Pallasite.Game.Persistence;
using Xunit;

namespace Game.Tests;

public sealed class WriteBehindOptionsTests
{
    [Theory]
    [InlineData(-1)]
    [InlineData(-30)]
    [InlineData(601)]
    public void StopSeconds_OutsideTheRange_IsRefused(int seconds)
    {
        using var provider = new ServiceCollection().AddOptions<WriteBehindOptions>().Configure(o => o.StopSeconds = seconds)
            .ValidateDataAnnotations().Services.BuildServiceProvider();

        var read = () => provider.GetRequiredService<IOptions<WriteBehindOptions>>().Value;

        read.Should().Throw<OptionsValidationException>();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(30)]
    [InlineData(600)]
    public void StopSeconds_InsideTheRange_IsKept(int seconds)
    {
        using var provider = new ServiceCollection().AddOptions<WriteBehindOptions>().Configure(o => o.StopSeconds = seconds)
            .ValidateDataAnnotations().Services.BuildServiceProvider();

        provider.GetRequiredService<IOptions<WriteBehindOptions>>().Value.StopSeconds.Should().Be(seconds);
    }
}
