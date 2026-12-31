using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.World;
using Pallasite.API.Packets;
using Pallasite.Caching;
using Pallasite.Caching.InMemory;
using Pallasite.Game;
using Xunit;

namespace Game.Tests;

/// <summary>A guild removed on one process: the members on the other one are refreshed, the ones on this one are the caller's</summary>
public class GuildSyncTests
{
    private readonly InMemoryRedisStore _shared = new();

    private async Task<(GuildSync Sync, IPlayerEntity Member)> CoreAsync(uint guildId, uint playerId = 1)
    {
        var cache = Substitute.For<ICacheManager>();
        cache.Shared.Returns(_shared);
        var member = Substitute.For<IPlayerEntity>();
        member.Player.Returns(new PlayerData { Id = playerId, GuildId = guildId });
        var world = Substitute.For<IWorld>();
        world.GetPlayers().Returns(new List<IPlayerEntity> { member });
        world.GetPlayerByPid(playerId).Returns(member); // the message carries the character id; a VID is another number
        member.Vid.Returns(playerId + 5000);
        world.GetPlayerById(playerId + 5000).Returns(member);
        var sync = new GuildSync(cache, new ServiceCollection().BuildServiceProvider().GetRequiredService<IServiceScopeFactory>(),
            NullLogger<GuildSync>.Instance, null, world);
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

    // a member expelled or promoted (a change of one member): only that player is refreshed on the other process
    [Fact]
    public async Task TwoProcesses_AChangeOfOneMember_RefreshesOnlyThatMemberAsync()
    {
        var a = await CoreAsync(7, 1);
        var b = await CoreAsync(7, 2); // the member that changed
        var c = await CoreAsync(7, 3); // another member of the same guild

        await a.Sync.AnnounceChangedAsync(7, 2);

        await WaitForRefreshAsync(b.Member);
        await b.Member.Received(1).RefreshGuildAsync();
        await c.Member.DidNotReceive().RefreshGuildAsync();
    }

    // the permissions of a rank changed: every member of the guild on the other process is refreshed
    [Fact]
    public async Task TwoProcesses_AChangeOfARank_RefreshesEveryMemberOfTheGuildAsync()
    {
        var a = await CoreAsync(7, 1);
        var b = await CoreAsync(7, 2);
        var c = await CoreAsync(7, 3);

        await a.Sync.AnnounceChangedAsync(7, 0);

        await WaitForRefreshAsync(b.Member);
        await WaitForRefreshAsync(c.Member);
        await a.Member.DidNotReceive().RefreshGuildAsync();
    }

    // the expulsion: the player on the other process is told with the text, then refreshed; a change of another kind says nothing
    [Fact]
    public async Task TwoProcesses_AnExpelledMember_IsToldOnTheOtherProcessAsync()
    {
        var a = await CoreAsync(7, 1);
        var b = await CoreAsync(7, 2); // the expelled one
        var c = await CoreAsync(7, 3);

        await a.Sync.AnnounceExpelledAsync(7, 2, "ExpelledGuild");

        await WaitForRefreshAsync(b.Member);
        b.Member.Connection.ReceivedCalls().Should().Contain(call => call.GetArguments().Any(x => x is ChatOutcoming && ((ChatOutcoming)x).Message.Contains("ExpelledGuild", StringComparison.Ordinal)),
            "the expelled player gets the text of the expulsion");
        c.Member.Connection.ReceivedCalls().Where(call => call.GetMethodInfo().Name == "Send").Should().BeEmpty();
    }

    private static async Task WaitForRefreshAsync(IPlayerEntity member)
    {
        for (var i = 0; i < 100 && member.ReceivedCalls().All(c => c.GetMethodInfo().Name != "RefreshGuildAsync"); i++)
        {
            await Task.Delay(20, TestContext.Current.CancellationToken);
        }
}
}
