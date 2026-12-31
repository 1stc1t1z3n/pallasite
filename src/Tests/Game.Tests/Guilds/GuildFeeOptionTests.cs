using AwesomeAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Pallasite.Game.Extensions;

namespace Game.Tests;

/// <summary>A guild fee that no character can hold stops the start: it could never be paid, and the charge takes it as an int</summary>
public class GuildFeeOptionTests
{
    [Theory]
    [InlineData("2000000000")]
    [InlineData("3000000000")]
    public async Task AFeeAtTheYangLimit_StopsTheStartAsync(string fee)
    {
        var start = Start(fee);
        await start.Should().ThrowAsync<OptionsValidationException>().WithMessage("*Game:Guild:CreateFee must be below 2000000000*");
    }

    [Fact]
    public async Task AFeeBelowIt_StartsAsync()
    {
        var start = Start("1999999999");
        await start.Should().NotThrowAsync();
    }

    private static Func<Task> Start(string fee)
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Game:Guild:CreateFee"] = fee }).Build();
        var services = new ServiceCollection().AddSingleton<IConfiguration>(config).AddGameOptions().BuildServiceProvider();
        return async () =>
        {
            await using (services)
            {
                await services.GetRequiredService<IAsyncStartupValidator>().ValidateAsync(TestContext.Current.CancellationToken);
            }
        };
    }
}
