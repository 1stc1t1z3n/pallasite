using AwesomeAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NSubstitute;
using Pallasite.Game.Persistence;
using Pallasite.Game.Persistence.Extensions;
using Xunit;

namespace Game.Tests;

public sealed class GameErasureRegistrationTests
{
    /// <summary>The login server only needs the game's context and the eraser: no save queue, staff log or cleanup of its own</summary>
    [Fact]
    public void AddGameErasure_RegistersTheEraserAndNoBackgroundService()
    {
        var services = new ServiceCollection().AddLogging().AddSingleton(Substitute.For<IHostEnvironment>())
            .AddSingleton<IConfiguration>(new ConfigurationBuilder().Build()).AddGameErasure();

        services.Should().NotContain(x => x.ServiceType == typeof(IHostedService));
        services.Should().NotContain(x => x.ServiceType == typeof(WriteBehindQueue) || x.ServiceType == typeof(GmCommandLog));
        services.Should().Contain(x => x.ServiceType == typeof(GameAccountEraser));
        services.Should().Contain(x => x.ServiceType == typeof(GameDbContext));
    }
}
