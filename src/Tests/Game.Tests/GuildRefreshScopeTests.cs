using AwesomeAssertions;
using Game.Tests.Extensions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using NSubstitute;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Guild;
using Pallasite.Extensions;
using Pallasite.Game.Extensions;
using Pallasite.Game.World.Entities;

namespace Game.Tests;

/// <summary>
/// A refresh of the guild can come from another game process while a handler of the same player works: each refresh
/// takes a scope, and so a database context, of its own.
/// </summary>
public sealed class GuildRefreshScopeTests
{
    [Fact]
    public async Task EachRefresh_ReadsTheGuildInAScopeOfItsOwnAsync()
    {
        var made = 0; // the scoped guild managers asked for a guild
        var experience = Substitute.For<IExperienceManager, ILoadable>();
        await using var services = new ServiceCollection()
            .AddCoreServices(new ConfigurationBuilder().Build())
            .AddGameServices()
            .AddSingleton(Substitute.For<IServerBase>())
            .AddPallasiteTestLogger()
            .UseInMemoryCache()
            .AddSingleton(Substitute.For<IHostEnvironment>())
            .AddSingleton<IConfiguration>(_ => new ConfigurationBuilder().AddPallasiteDefaults()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Database:Provider"] = "sqlite", ["Database:ConnectionString"] = "Data Source=guild_refresh.db",
                }).Build())
            .Replace(new ServiceDescriptor(typeof(IExperienceManager), _ => experience, ServiceLifetime.Singleton))
            .Replace(new ServiceDescriptor(typeof(IFileProvider), _ => Substitute.For<IFileProvider>(),
                ServiceLifetime.Singleton))
            .Replace(ServiceDescriptor.Scoped(_ =>
            {
                made++;
                return Substitute.For<IGuildManager>();
            }))
            .BuildServiceProvider();
        using var player = ActivatorUtilities.CreateInstance<PlayerEntity>(services,
            new PlayerData { Id = 1, Name = "Membro", Level = 1 }, Substitute.For<IGameConnection>());
        var before = made;

        await player.RefreshGuildAsync();
        await player.RefreshGuildAsync();

        (made - before).Should().Be(2);
    }
}
