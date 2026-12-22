using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.World;
using Pallasite.Caching;
using Pallasite.Caching.InMemory;
using Pallasite.Game;
using Xunit;

namespace Game.Tests;

/// <summary>A guild removed on one process: the members on the other one are refreshed, the ones on this one are the caller's</summary>
public class GuildSyncTests
{
    private readonly InMemoryRedisStore _shared = new();

    private async Task<(GuildSync Sync, IPlayerEntity Member)> CoreAsync(uint guildId)
    {
        var cache = Substitute.For<ICacheManager>();
        cache.Shared.Returns(_shared);
        var member = Substitute.For<IPlayerEntity>();
        member.Player.Returns(new PlayerData { Id = 1, GuildId = guildId });
        var world = Substitute.For<IWorld>();
        world.GetPlayers().Returns(new List<IPlayerEntity> { member });
        var sync = new GuildSync(cache, new ServiceCollection().BuildServiceProvider().GetRequiredService<IServiceScopeFactory>(),
            NullLogger<GuildSync>.Instance, world);
        await sync.LoadAsync();
        return (sync, member);
    }

    [Fact]
    public async Task TwoProcesses_AGuildRemovedOnOne_RefreshesTheMembersOfTheOtherAsync()
    {
        var a = await CoreAsync(7);
        var b = await CoreAsync(7);
        var other = await CoreAsync(8); // a member of another guild is left alone

        await a.Sync.AnnounceRemovedAsync(7);

        for (var i = 0; i < 100 && b.Member.ReceivedCalls().All(c => c.GetMethodInfo().Name != "RefreshGuildAsync"); i++)
        {
            await Task.Delay(20, TestContext.Current.CancellationToken);
        }

        await b.Member.Received(1).RefreshGuildAsync();
        await a.Member.DidNotReceive().RefreshGuildAsync(); // this process refreshes its own
        await other.Member.DidNotReceive().RefreshGuildAsync();
    }
}
