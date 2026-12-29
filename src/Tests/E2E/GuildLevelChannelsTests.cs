using System.Collections.Concurrent;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Pallasite.API.Game.Guild;
using Pallasite.API.Game.Types.Players;
using Pallasite.API.Packets.Guild;
using Pallasite.API;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Entities;
using Pallasite.Caching;
using Pallasite.Caching.InMemory;
using Pallasite.Game.Persistence;
using Pallasite.Game.Persistence.Entities;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>A member's level and share of experience, as a member on another process learns them</summary>
public sealed class GuildLevelChannelsTests
{
    private static readonly TimeSpan Timeout = HeadlessClient.DefaultTimeout;

    // the tests ship no guild experience table, and without one a guild takes no donation
    private sealed class SmallTable : IGuildExperienceManager, ILoadable
    {
        public byte MaxLevel => 3;
        public uint GetNeededExperience(byte level) => level switch { 1 => 300u, 2 => 500u, _ => 0u };
        public Task LoadAsync(CancellationToken token = default) => Task.CompletedTask;
    }

    private static TestServer Channel(int channel, IRedisStore realm) => new()
    {
        Configuration = new Dictionary<string, string?>
        {
            ["Hosting:ChannelId"] = channel == 1 ? "1" : "2",
            ["Game:Channels:0:Id"] = "1", ["Game:Channels:0:Name"] = "CH1",
            ["Game:Channels:1:Id"] = "2", ["Game:Channels:1:Name"] = "CH2",
        },
        ReplaceServices = services =>
        {
            services.RemoveAllKeyed<IRedisStore>(CacheStoreType.SHARED);
            services.AddKeyedSingleton<IRedisStore>(CacheStoreType.SHARED, realm);
            services.RemoveAll<IGuildExperienceManager>();
            services.AddSingleton<IGuildExperienceManager, SmallTable>();
        },
    };

    // the database is behind the level of who plays: reading the guild again must not take it back
    [Fact]
    public async Task AGuildReadAgain_HasTheLiveLevelOfWhoPlaysHere_ButNotOfHiddenStaffAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = Channel(1, new InMemoryRedisStore());
        await server.InitializeAsync();
        var (reads, _) = await server.EnterGameAsync("lidoa", "Lidoa", ct);
        await using var _ = reads;
        var (grows, _) = await server.EnterGameAsync("lidob", "Lidob", ct);
        await using var __ = grows;
        var (reader, grower) = ((PlayerEntity)server.Player("Lidoa"), (PlayerEntity)server.Player("Lidob"));
        using (var scope = server.Services.CreateScope())
        {
            var guilds = scope.ServiceProvider.GetRequiredService<IGuildManager>();
            var id = (await guilds.CreateGuildAsync("Lidos", reader.Player.Id, ct)).Id;
            await guilds.AddMemberAsync(id, grower.Player.Id, 3, ct);
        }

        await server.OnTheTickAsync(grower.RefreshGuildAsync);
        async Task<byte> ReadAgainAsync()
        {
            await reads.SyncAsync(ct);
            var mark = reads.PacketLog.Count;
            await server.OnTheTickAsync(reader.RefreshGuildAsync);
            await reads.SyncAsync(ct);
            return reads.PacketLog.Skip(mark).Select(e => e.Packet).OfType<GuildMemberPacket>().Single(p => p.Members.Length == 2)
                .Members.Single(m => m.PlayerId == grower.Player.Id).Level;
        }

        var saved = await ReadAgainAsync();
        await server.OnTheTickAsync(() => grower.SetPoint(EPoint.LEVEL, 4));
        (await ReadAgainAsync()).Should().Be(4);

        await server.OnTheTickAsync(() => grower.Groups.Add(PermGroup.OperatorGroup));
        await grows.ChatAsync("/invisible", ct);
        await TestServer.WaitUntilAsync(() => Task.FromResult(grower.StaffWatching), "he watches", ct);
        await server.OnTheTickAsync(() => grower.SetPoint(EPoint.LEVEL, 5));
        (await ReadAgainAsync()).Should().Be(saved, "nothing is told of who watches unseen");
    }

    /// <summary>Nivelb stays on channel 1 and grows, Nivela stays on channel 2 and is told</summary>
    private static async Task<(HeadlessClient Grows, PlayerEntity Grower, HeadlessClient Told, uint Guild)> GuildOnTwoAsync(TestServer one,
        TestServer two, CancellationToken ct)
    {
        // the database of the realm is one; here each server has its own, so the guild is made on both, in one order.
        // On channel 1 stays the one who grows, on channel 2 the one who is told
        async Task<(HeadlessClient Bot, PlayerEntity Player, uint Guild)> GuildAsync(TestServer server, string account, string stays)
        {
            var (a, _) = await server.EnterGameAsync(account + "a", "Nivela", ct);
            var (b, _) = await server.EnterGameAsync(account + "b", "Nivelb", ct);
            var (pa, pb) = ((PlayerEntity)server.Player("Nivela"), (PlayerEntity)server.Player("Nivelb"));
            uint id;
            using (var scope = server.Services.CreateScope())
            {
                var guilds = scope.ServiceProvider.GetRequiredService<IGuildManager>();
                id = (await guilds.CreateGuildAsync("Nivel", pa.Player.Id, ct)).Id;
                await guilds.AddMemberAsync(id, pb.Player.Id, 3, ct);
            }

            var (bot, player, gone, goneName) = stays == "Nivela" ? (a, pa, b, "Nivelb") : (b, pb, a, "Nivela");
            await gone.DisposeAsync();
            await TestServer.WaitUntilAsync(() => Task.FromResult(server.World.GetPlayer(goneName) is null), goneName + " left", ct);
            await server.OnTheTickAsync(player.RefreshGuildAsync);
            return (bot, player, id);
        }

        var (grows, grower, guild) = await GuildAsync(one, "um", "Nivelb");
        var (told, _, there) = await GuildAsync(two, "dois", "Nivela");
        there.Should().Be(guild);
        return (grows, grower, told, guild);
    }

    [Fact]
    public async Task ALevelByAStaffCommand_IsTold_ButNotWhileHeIsHidden_NorToWhoNoLongerHasHimAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var realm = new InMemoryRedisStore();
        await using var one = Channel(1, realm);
        await using var two = Channel(2, realm);
        await one.InitializeAsync();
        await two.InitializeAsync();
        var (grows, grower, told, _) = await GuildOnTwoAsync(one, two, ct);
        await using var __ = grows;
        await using var ___ = told;
        await one.OnTheTickAsync(() => grower.Groups.Add(PermGroup.OperatorGroup));
        var published = new ConcurrentQueue<GuildChangedMessage>();
        var subscriber = realm.Subscribe();
        subscriber.Register<GuildChangedMessage>(GuildChangedMessage.Channel, published.Enqueue);
        subscriber.Listen();
        Task LineAsync(byte level) =>
            told.WaitForAsync<GuildMemberPacket>(p => p.Members is [var m] && m.PlayerId == grower.Player.Id && m.Level == level, Timeout, ct);
        async Task<int> ToldOfHimAsync(int mark)
        {
            await two.OnTheTickAsync(() => { });
            await told.SyncAsync(ct);
            return told.PacketLog.Skip(mark).Count(e => e.Packet is GuildMemberPacket p && p.Members.Any(m => m.PlayerId == grower.Player.Id));
        }

        await told.SyncAsync(ct);
        await grows.ChatAsync("/level 5", ct); // the last level of the test data
        await LineAsync(5);
        await grows.ChatAsync("/level 2", ct); // and down
        await LineAsync(2);

        // hidden as staff: nothing is said of him, until he shows himself
        await grows.ChatAsync("/invisible", ct);
        await TestServer.WaitUntilAsync(() => one.ReadAsync(() => grower.StaffWatching), "he watches", ct);
        published.Clear();
        await told.SyncAsync(ct);
        var before = told.PacketLog.Count;
        await grows.ChatAsync("/level 4", ct);
        await TestServer.WaitUntilAsync(() => one.ReadAsync(() => grower.Player.Level == 4), "level 4", ct);
        (await ToldOfHimAsync(before)).Should().Be(0);
        await grows.ChatAsync("/invisible", ct);
        await LineAsync(4);
        // a later level marks the place in the order of publishing: since he hid, one message of the 4 (his showing himself) and then it
        await grows.ChatAsync("/level 2", ct);
        await TestServer.WaitUntilAsync(() => Task.FromResult(published.Any(m => m.Level == 2)), "level 2 published", ct);
        published.Select(m => (int?)m.Level).Should().Equal(4, 2);
        await LineAsync(2);

        // no longer of the guild where the message arrives: nothing to say of him there
        using (var scope = two.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<GameDbContext>().GuildMembers.Where(x => x.PlayerId == grower.Player.Id)
                .ExecuteDeleteAsync(ct);
        }

        var stays = (PlayerEntity)two.Player("Nivela");
        await two.OnTheTickAsync(stays.RefreshGuildAsync);
        await told.SyncAsync(ct);
        before = told.PacketLog.Count;
        published.Clear();
        await grows.ChatAsync("/level 3", ct);
        await TestServer.WaitUntilAsync(() => Task.FromResult(!published.IsEmpty), "the level published", ct);
        (await ToldOfHimAsync(before)).Should().Be(0);
    }

    [Fact]
    public async Task ALevelAndAShare_ReachTheMembersOnAnotherProcessAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var realm = new InMemoryRedisStore();
        await using var one = Channel(1, realm);
        await using var two = Channel(2, realm);
        await one.InitializeAsync();
        await two.InitializeAsync();

        var (grows, grower, told, guild) = await GuildOnTwoAsync(one, two, ct);
        await using var _ = grows;
        await using var __ = told;

        var published = new ConcurrentQueue<GuildChangedMessage>();
        var subscriber = realm.Subscribe();
        subscriber.Register<GuildChangedMessage>(GuildChangedMessage.Channel, published.Enqueue);
        subscriber.Listen();

        await told.SyncAsync(ct);
        var mark = told.PacketLog.Count;
        await one.OnTheTickAsync(() => grower.SetPoint(EPoint.LEVEL, 2));
        await told.WaitForAsync<GuildMemberPacket>(p => p.Members is [var m] && m.PlayerId == grower.Player.Id && m.Level == 2, Timeout, ct);
        await told.SyncAsync(ct);
        published.Should().ContainSingle();
        // the line alone: who is on another process is not shown as online here
        told.PacketLog.Skip(mark).Select(e => e.Packet).Should().NotContain(p => p is GuildMemberOnlinePacket);

        // the share: the donation has the others read the guild again (the second database gets the row the one of the realm would have)
        using (var scope = two.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<GameDbContext>().GuildMembers.Where(x => x.PlayerId == grower.Player.Id)
                .ExecuteUpdateAsync(x => x.SetProperty(m => m.SpentExperience, 200u), ct);
        }

        await one.OnTheTickAsync(() => grower.SetPoint(EPoint.EXPERIENCE, 250));
        published.Clear();
        await grows.SendAsync(new GuildExperienceInvestPacket { Amount = 200 }, ct);
        await told.WaitForAsync<GuildMemberPacket>(p => p.Members.Any(m => m.PlayerId == grower.Player.Id && m.SpentExperience == 200), Timeout, ct);
        published.Should().ContainSingle();
    }
}
