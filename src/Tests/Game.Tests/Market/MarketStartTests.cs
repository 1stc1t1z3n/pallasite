using Game.Tests.Extensions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using NSubstitute;
using Pallasite.API;
using Pallasite.Extensions;
using Pallasite.Game.Extensions;
using Pallasite.Game.Market;
using Xunit;

namespace Game.Tests;

/// <summary>The market with the services of the game's own host (<c>AddGameServices</c>), not the ones of the Single host</summary>
public sealed class MarketStartTests
{
    private static ServiceProvider Build(bool withoutSanctions)
    {
        var services = new ServiceCollection()
            .AddCoreServices(new ConfigurationBuilder().Build())
            .AddGameServices()
            .AddSingleton(Substitute.For<IServerBase>())
            .AddPallasiteTestLogger()
            .UseInMemoryCache()
            .AddSingleton(Substitute.For<IHostEnvironment>())
            .AddSingleton<IConfiguration>(_ => new ConfigurationBuilder()
                .AddPallasiteDefaults()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    { "Database:Provider", "sqlite" },
                    { "Database:ConnectionString", "Data Source=marketstart.db" },
                    { "Game:Market:Enabled", "true" },
                })
                .Build())
            .Replace(new ServiceDescriptor(typeof(IFileProvider), _ => Substitute.For<IFileProvider>(), ServiceLifetime.Singleton));
        if (withoutSanctions) services.RemoveAll<ISanctionService>();
        return services.BuildServiceProvider();
    }

    [Fact]
    public async Task TheGamesOwnHost_HasTheSanctionsService_AndTheMarketStartsOnItAsync()
    {
        await using var provider = Build(withoutSanctions: false);
        using (var scope = provider.CreateScope()) Assert.NotNull(scope.ServiceProvider.GetService<ISanctionService>());

        var job = provider.GetServices<IHostedService>().OfType<MarketEndJob>().Single();
        await job.StartAsync(TestContext.Current.CancellationToken);
        await job.StopAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task TheMarketDoesNotStart_WhenTheHostHasNoSanctionsServiceAsync()
    {
        await using var provider = Build(withoutSanctions: true);

        var job = provider.GetServices<IHostedService>().OfType<MarketEndJob>().Single();
        var start = () => job.StartAsync(TestContext.Current.CancellationToken);

        await Assert.ThrowsAsync<InvalidOperationException>(start);
    }
}
