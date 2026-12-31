using AwesomeAssertions;
using Core.Persistence;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NSubstitute;
using Pallasite;
using Pallasite.API.Game.Guild;
using Pallasite.Game;
using Pallasite.API;
using Pallasite.Game.Persistence;
using Pallasite.Game.Persistence.Extensions;
using Xunit;

namespace Game.Tests;

public sealed class StopOrderTests
{
    /// <summary>Hosted services stop in reverse order: what writes at its stop through the queue must stop before it</summary>
    [Fact]
    public void TheStaffLogAndTheCleanup_StopBeforeTheWriteBehindQueue()
    {
        using var provider = new ServiceCollection().AddLogging().AddSingleton(Substitute.For<IHostEnvironment>())
            .AddSingleton<IConfiguration>(new ConfigurationBuilder().Build()).AddGameDatabase()
            .Configure<DatabaseOptions>(HostingOptions.MODE_GAME, o => { o.ConnectionString = "Data Source=:memory:"; o.Provider = DatabaseProvider.SQLITE; })
            .BuildServiceProvider();

        var order = provider.GetServices<IHostedService>().Select(x => x.GetType()).ToList();

        var queue = order.IndexOf(typeof(WriteBehindQueue));
        queue.Should().BeGreaterThanOrEqualTo(0);
        order.IndexOf(typeof(GmCommandLog)).Should().BeGreaterThan(queue);
        order.IndexOf(typeof(MovementRetentionService)).Should().BeGreaterThan(queue);
    }

    /// <summary>After an unknown outcome the lookup only decides about the empty guild; it never touches the player (no refund)</summary>
    [Theory]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public async Task LeaderIsMember_SaysWhatTheDatabaseHas(bool member, bool expected)
    {
        var guilds = Substitute.For<IGuildManager>();
        guilds.GetGuildForPlayerAsync(9, Arg.Any<CancellationToken>())
            .Returns(member ? new GuildData { Id = 5, Name = "G" } : null);
        using var provider = new ServiceCollection().AddSingleton(guilds).BuildServiceProvider();

        (await GuildFounding.LeaderIsMemberAsync(provider.GetRequiredService<IServiceScopeFactory>(), 5, 9)).Should().Be(expected);
    }

    [Fact]
    public async Task LeaderIsMember_WhenTheDatabaseCannotBeAsked_LeavesTheGuildAloneAsync()
    {
        var guilds = Substitute.For<IGuildManager>();
        guilds.GetGuildForPlayerAsync(9, Arg.Any<CancellationToken>()).Returns<GuildData?>(_ => throw new TimeoutException());
        using var provider = new ServiceCollection().AddSingleton(guilds).BuildServiceProvider();

        (await GuildFounding.LeaderIsMemberAsync(provider.GetRequiredService<IServiceScopeFactory>(), 5, 9)).Should().BeTrue("a guild with a leader is never lost");
    }
}
