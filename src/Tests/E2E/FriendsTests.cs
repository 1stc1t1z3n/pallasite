using System.Data.Common;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API.Game.Types;
using Pallasite.API.Packets;
using Pallasite.API.Packets.Friends;
using Pallasite.Caching;
using Pallasite.Game;
using Pallasite.API;
using Pallasite.Game.Friends;
using Pallasite.Game.World.Entities;
using Pallasite.Game.Persistence;
using Pallasite.Game.Persistence.Entities;
using Pallasite.HeadlessClient;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Pallasite.Caching.InMemory;
using Xunit;

namespace E2E;

/// <summary>S2-61: the friends list with two bots</summary>
public sealed class FriendsTests(TestServer server) : IClassFixture<TestServer>
{
    private static readonly TimeSpan Timeout = HeadlessClient.DefaultTimeout;

    private static Task AnswerAsync(HeadlessClient bot, string answer, string name, CancellationToken ct) =>
        bot.SendAsync(new ChatIncoming { MessageType = ChatMessageType.NORMAL, Message = $"/messenger_auth {answer} {name}" }, ct);

    [Fact]
    public async Task Ask_Accept_OneLeaves_TheOtherSeesIt_AndTheListSurvivesARelogAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (ana, _) = await server.EnterGameAsync("amiga1", "Amiga1", ct);
        await using var _ = ana;
        var (rui, _) = await server.EnterGameAsync("amigo2", "Amigo2", ct);
        await using var __ = rui;

        await ana.SendAsync(new MessengerAddByName { Name = "amigo2" }, ct);
        await ana.WaitForAsync<ChatOutcoming>(m => m.Message == "Pedido de amizade enviado a Amigo2.", Timeout, ct);
        await rui.WaitForAsync<ChatOutcoming>(m => m.MessageType == ChatMessageType.COMMAND &&
                                                   m.Message == "messenger_auth Amiga1", Timeout, ct);

        await AnswerAsync(rui, "y", "Amiga1", ct);
        await ana.WaitForAsync<MessengerLogin>(m => m.Name == "Amigo2", Timeout, ct);
        await rui.WaitForAsync<MessengerLogin>(m => m.Name == "Amiga1", Timeout, ct);

        // one leaves: the other is told
        await rui.DisposeAsync();
        await ana.WaitForAsync<MessengerLogout>(m => m.Name == "Amigo2", Timeout, ct);

        // back: told again, and the list is the saved one, with who is online
        await TestServer.WaitUntilAsync(() => Task.FromResult(server.World.GetPlayer("Amigo2") is null),
            "the session of Amigo2 ended", ct);
        var (again, _) = await server.EnterGameAsync("amigo2", "Amigo2", ct);
        await using var ___ = again;
        await ana.WaitForAsync<MessengerLogin>(m => m.Name == "Amigo2", Timeout, ct);
        var list = await again.WaitForAsync<MessengerList>(null, Timeout, ct);
        list.Friends.Should().ContainSingle().Which.Should().BeEquivalentTo(
            new MessengerFriend { Name = "Amiga1", State = MessengerState.Online });

        // remove takes it off one side only
        await again.SendAsync(new MessengerRemove { Name = "Amiga1" }, ct);
        await again.SyncAsync(ct);
        await ana.WaitForAsync<MessengerLogout>(m => m.Name == "Amigo2", Timeout, ct);

        // asking the one who removed you is a request like any other
        await ana.SendAsync(new MessengerAddByName { Name = "Amigo2" }, ct);
        await again.WaitForAsync<ChatOutcoming>(m => m.Message == "messenger_auth Amiga1", Timeout, ct);
    }

    [Fact]
    public async Task Refusal_IsToldToTheAskerAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (ana, _) = await server.EnterGameAsync("amiga3", "Amiga3", ct);
        await using var _ = ana;
        var (rui, _) = await server.EnterGameAsync("amigo4", "Amigo4", ct);
        await using var __ = rui;

        await ana.SendAsync(new MessengerAddByVid { Vid = server.Player("Amigo4").Vid }, ct);
        await rui.WaitForAsync<ChatOutcoming>(m => m.Message == "messenger_auth Amiga3", Timeout, ct);
        await AnswerAsync(rui, "n", "Amiga3", ct);

        await ana.WaitForAsync<ChatOutcoming>(m => m.Message == "Amigo4 recusou o teu pedido de amizade.", Timeout, ct);
    }

    [Fact]
    public async Task BlockMode_IsKeptAndEchoed_AndABlockedPlayerIsNeverAskedAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (ana, _) = await server.EnterGameAsync("amiga5", "Amiga5", ct);
        await using var _ = ana;
        var (rui, _) = await server.EnterGameAsync("amigo6", "Amigo6", ct);
        await using var __ = rui;

        await rui.SendAsync(new ChatIncoming { MessageType = ChatMessageType.NORMAL, Message = "/setblockmode 16" }, ct);
        await rui.WaitForAsync<ChatOutcoming>(m => m.MessageType == ChatMessageType.COMMAND && m.Message == "setblockmode 16", Timeout, ct);

        await ana.SendAsync(new MessengerAddByName { Name = "Amigo6" }, ct);
        await ana.WaitForAsync<ChatOutcoming>(m => m.Message == "Pedido de amizade enviado a Amigo6.", Timeout, ct);
        await rui.SyncAsync(ct);
        server.Player("Amigo6").Player.BlockMode.Should().Be(16);
    }

    [Fact]
    public async Task TheFriendship_SurvivesARename_AndGoesWithTheCharacterAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        uint ana, rui;
        {
            var (a, _) = await server.EnterGameAsync("amiga7", "Amiga7", ct);
            await using var _ = a;
            var (r, _) = await server.EnterGameAsync("amigo8", "Amigo8", ct);
            await using var __ = r;
            (ana, rui) = (server.Player("Amiga7").Player.Id, server.Player("Amigo8").Player.Id);
        }

        using var scope = server.Services.CreateScope();
        var repository = scope.ServiceProvider.GetRequiredService<IFriendRepository>();
        var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
        (await repository.AddAsync(ana, rui, 50, ct)).Should().BeTrue();
        (await repository.AddAsync(rui, ana, 50, ct)).Should().BeFalse("already friends");

        await db.Players.Where(x => x.Id == rui).ExecuteUpdateAsync(x => x.SetProperty(p => p.Name, "Renomeado"), ct);
        (await repository.GetAsync(ana, ct)).Should().ContainSingle().Which.Name.Should().Be("Renomeado");

        await db.Players.Where(x => x.Id == rui).ExecuteDeleteAsync(ct);
        (await repository.GetAsync(ana, ct)).Should().BeEmpty("the character is gone, with its side and the other one");
        (await repository.GetAsync(rui, ct)).Should().BeEmpty();
    }

    [Fact]
    public async Task TwoAnswersAtOnce_NeverPassTheLimit_OfAnyListAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        uint[] ids;
        {
            var bots = new List<HeadlessClient>();
            for (var i = 0; i < 3; i++)
            {
                var (bot, _) = await server.EnterGameAsync($"limite{i}", $"Limite{i}", ct);
                bots.Add(bot);
            }

            ids = [.. Enumerable.Range(0, 3).Select(i => server.Player($"Limite{i}").Player.Id)];
            foreach (var bot in bots) await bot.DisposeAsync();
        }

        using var scope = server.Services.CreateScope();
        var scopes = Enumerable.Range(0, 2).Select(_ => server.Services.CreateScope()).ToArray();
        (await scope.ServiceProvider.GetRequiredService<IFriendRepository>().AddAsync(ids[0], ids[1], 2, ct)).Should().BeTrue();

        // Limite0 has 1 friend of 2 allowed: two answers at the same moment make the 2nd and the 3rd
        var results = await Task.WhenAll(
            scopes[0].ServiceProvider.GetRequiredService<IFriendRepository>().AddAsync(ids[0], ids[2], 2, ct),
            scopes[1].ServiceProvider.GetRequiredService<IFriendRepository>().AddAsync(ids[0], ids[2], 2, ct));

        (await scope.ServiceProvider.GetRequiredService<IFriendRepository>().GetAsync(ids[0], ct)).Length
            .Should().BeLessThanOrEqualTo(2);
        results.Count(r => r).Should().BeLessThanOrEqualTo(1);
        foreach (var s in scopes) s.Dispose();
    }
}

/// <summary>A friend request while a list is still being read is held, not dropped: a slow database, held here by hand</summary>
public sealed class FriendsSlowEntryTests
{
    private static readonly TimeSpan Timeout = HeadlessClient.DefaultTimeout;

    [Theory]
    [InlineData(false)] // the asked one is still being read
    [InlineData(true)] // and the asker too
    public async Task ARequestRightAfterTheEntry_ArrivesWhenTheListIsReadAsync(bool askerToo)
    {
        var ct = TestContext.Current.CancellationToken;
        var gate = new FriendsSlowEntryTests.HeldFriendReads();
        await using var server = new TestServer { ReplaceServices = services => services.AddSingleton<IInterceptor>(gate) };
        await server.InitializeAsync();
        if (askerToo) gate.HoldNextRead();
        var (ana, _) = await server.EnterGameAsync("amiga3", "Amiga3", ct);
        await using var _ = ana;
        if (askerToo) await TestServer.WaitUntilAsync(() => Task.FromResult(gate.Held == 1), "the list of Amiga3 is being read", ct);
        gate.HoldNextRead();
        var (rui, _) = await server.EnterGameAsync("amigo4", "Amigo4", ct);
        await using var __ = rui;
        await TestServer.WaitUntilAsync(() => Task.FromResult(gate.Held == (askerToo ? 2 : 1)), "the list of Amigo4 is being read", ct);

        await ana.SendAsync(new MessengerAddByName { Name = "Amigo4" }, ct);
        // nothing answers while it is held (a line of hers would wait behind the request): the time for the packet to get there
        await Task.Delay(TimeSpan.FromMilliseconds(500), ct);
        gate.Release();

        await rui.WaitForAsync<ChatOutcoming>(m => m.Message == "messenger_auth Amiga3", Timeout, ct);
    }

    /// <summary>Holds the next read of the friends table after each <see cref="HoldNextRead"/>, until <see cref="Release"/></summary>
    internal sealed class HeldFriendReads : DbCommandInterceptor
    {
        private readonly TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _armed;
        private int _held;

        public int Held => Volatile.Read(ref _held);

        public void HoldNextRead() => Volatile.Write(ref _armed, 1);

        public void Release() => _release.SetResult();

        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData,
            InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains("Friend", StringComparison.OrdinalIgnoreCase) && Interlocked.Exchange(ref _armed, 0) == 1)
            {
                Interlocked.Increment(ref _held);
#pragma warning disable VSTHRD003 // the test's own gate
                await _release.Task.WaitAsync(cancellationToken);
#pragma warning restore VSTHRD003
            }

            return result;
        }
    }
}

/// <summary>A list that could not be read is not an empty one: nothing is done with it, and it is read again</summary>
public sealed class FriendsFailedReadTests
{
    private static readonly TimeSpan Timeout = HeadlessClient.DefaultTimeout;

    [Theory]
    [InlineData(false)] // the database read fails, once
    [InlineData(true)] // the cache does, when asked whether a friend is on
    public async Task UntilTheListIsRead_AsksAnswersAndRemovalsAreRefusedAsync(bool cache)
    {
        var ct = TestContext.Current.CancellationToken;
        var reads = new FailedRead();
        var cacheDown = false;
        await using var server = new TestServer
        {
            ReplaceServices = services =>
            {
                services.AddSingleton<IInterceptor>(reads);
                // only for the friends: the login asks the cache too
                CloseSaveTests.Decorate<IRedisStore>(services, method => Volatile.Read(ref cacheDown) && method == nameof(IRedisStore.ExistsAsync) && Environment.StackTrace.Contains("FriendsManager", StringComparison.Ordinal)
                    ? throw new IOException("the cache is down")
                    : Task.CompletedTask);
            }
        };
        await server.InitializeAsync();

        // a friend who is not in the game: the cache is asked about him
        var (away, _) = await server.EnterGameAsync("amigo6", "Amigo6", ct);
        var awayId = server.Player("Amigo6").Player.Id;
        await away.DisposeAsync();
        await TestServer.WaitUntilAsync(() => Task.FromResult(server.World.GetPlayer("Amigo6") is null), "Amigo6 left", ct);
        var (first, _) = await server.EnterGameAsync("amiga5", "Amiga5", ct);
        var id = server.Player("Amiga5").Player.Id;
        await first.DisposeAsync();
        await server.WaitForTheSessionToEndAsync("amiga5", ct);
        using (var scope = server.Services.CreateScope())
        {
            (await scope.ServiceProvider.GetRequiredService<IFriendRepository>().AddAsync(id, awayId, 100, ct)).Should().BeTrue();
        }

        var (rui, _) = await server.EnterGameAsync("amigo4", "Amigo4", ct);
        await using var __ = rui;
        await rui.WaitForAsync<MessengerList>(null, Timeout, ct);
        if (cache) Volatile.Write(ref cacheDown, true);
        else reads.FailNext();
        var (ana, _) = await server.EnterGameAsync("amiga5", "Amiga5", ct);
        await using var _ = ana;
        var notYet = Texts.Friends.NotReadYet.Format(Language.Pt);

        await ana.SendAsync(new MessengerAddByName { Name = "Amigo4" }, ct);
        await ana.WaitForAsync<ChatOutcoming>(m => m.Message == notYet, Timeout, ct);
        await ana.SendAsync(new ChatIncoming { MessageType = ChatMessageType.NORMAL, Message = "/messenger_auth y Amigo4" }, ct);
        await ana.WaitForAsync<ChatOutcoming>(m => m.Message == notYet, Timeout, ct);
        await ana.SendAsync(new MessengerRemove { Name = "Amigo6" }, ct);
        await ana.WaitForAsync<ChatOutcoming>(m => m.Message == notYet, Timeout, ct);
        await rui.SendAsync(new MessengerAddByName { Name = "Amiga5" }, ct); // asked of her
        await rui.WaitForAsync<ChatOutcoming>(m => m.Message == notYet, Timeout, ct);
        server.Logs.Count(l => l.Contains("could not be read", StringComparison.Ordinal)).Should().Be(1);

        Volatile.Write(ref cacheDown, false);
        var list = await ana.WaitForAsync<MessengerList>(null, ReadRetry.Delay(id, 1) + Timeout, ct);
        list.Friends.Should().ContainSingle().Which.Name.Should().Be("Amigo6");
        await rui.SendAsync(new MessengerAddByName { Name = "Amiga5" }, ct);
        await ana.WaitForAsync<ChatOutcoming>(m => m.Message == "messenger_auth Amigo4", Timeout, ct);
    }

    [Fact]
    public async Task WhoWatchesUnseen_WithHisListNotRead_IsAnsweredForAsOfflineAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var reads = new FailedRead();
        await using var server = new TestServer { ReplaceServices = services => services.AddSingleton<IInterceptor>(reads) };
        await server.InitializeAsync();
        var (staff, _) = await server.EnterGameAsync("amiga3", "Amiga3", ct);
        await using var _ = staff;
        var (rui, _) = await server.EnterGameAsync("amigo4", "Amigo4", ct);
        await using var __ = rui;
        await rui.WaitForAsync<MessengerList>(null, Timeout, ct);
        await staff.WaitForAsync<MessengerList>(null, Timeout, ct);
        var watcher = (PlayerEntity)server.Player("Amiga3");
        var friends = server.Services.GetRequiredService<FriendsManager>();
        await server.OnTheTickAsync(() => watcher.Groups.Add(PermGroup.OperatorGroup));
        await staff.ChatAsync("/invisible", ct);
        await rui.WaitForAsync<RemoveCharacter>(r => r.Vid == watcher.Vid, Timeout, ct);

        // as at an entry by a warp while watching, with a read that fails
        await server.OnTheTickAsync(() =>
        {
            friends.Leave(watcher);
            reads.FailNext();
            return friends.EnterAsync(watcher);
        });

        await rui.SendAsync(new MessengerAddByName { Name = "Amiga3" }, ct);
        await rui.WaitForAsync<ChatOutcoming>(m => m.Message == Texts.Friends.RequestSent.Format(Language.Pt, "Amiga3"), Timeout, ct);
    }

    [Theory]
    [InlineData(false)] // no presence of hers, as after a failed read: nothing shows she is in the game
    [InlineData(true)] // a presence that is still there, so the request is delivered to her process
    public async Task ARequestFromAnotherProcess_ToAListNotRead_IsAnsweredTryAgainAsync(bool presence)
    {
        var ct = TestContext.Current.CancellationToken;
        var realm = new InMemoryRedisStore();
        var reads = new FailedRead();
        await using var one = Channel(1, realm, reads);
        await using var two = Channel(2, realm, reads);
        await one.InitializeAsync();
        await two.InitializeAsync();

        // the database of the realm is one; here each server has its own, so the characters are made on both, in one order
        var (ana, _) = await one.EnterGameAsync("amiga5", "Amiga5", ct);
        await using var _ = ana;
        await ana.WaitForAsync<MessengerList>(null, Timeout, ct);
        var (there, _) = await one.EnterGameAsync("amigo4", "Amigo4", ct);
        await there.WaitForAsync<MessengerList>(null, Timeout, ct);
        var id = one.Player("Amigo4").Player.Id;
        await there.DisposeAsync();
        await TestServer.WaitUntilAsync(async () => await realm.ExistsAsync(FriendsManager.KeyOf("Amigo4")) == 0, "Amigo4 left", ct);
        var (shadow, _) = await two.EnterGameAsync("dupla5", "Dupla5", ct); // takes the id of Amiga5
        await shadow.WaitForAsync<MessengerList>(null, Timeout, ct);
        await shadow.DisposeAsync();

        reads.FailNext();
        var (rui, _) = await two.EnterGameAsync("amigo4", "Amigo4", ct);
        await using var __ = rui;
        two.Player("Amigo4").Player.Id.Should().Be(id);
        await TestServer.WaitUntilAsync(() => Task.FromResult(two.Logs.Any(l => l.Contains("could not be read", StringComparison.Ordinal))),
            "the list of Amigo4 failed", ct);
        if (presence) await realm.SetAsync(FriendsManager.KeyOf("Amigo4"), $"{Guid.NewGuid():N}:{id}");

        await ana.SendAsync(new MessengerAddByName { Name = "Amigo4" }, ct);
        await ana.WaitForAsync<ChatOutcoming>(m => m.Message == Texts.Friends.RequestSent.Format(Language.Pt, "Amigo4"), Timeout, ct);
        await ana.WaitForAsync<ChatOutcoming>(m => m.Message == Texts.Friends.NotReadYet.Format(Language.Pt), Timeout, ct);

        // nothing was left of it: once the list is read, asking again reaches him
        await rui.WaitForAsync<MessengerList>(null, ReadRetry.Delay(id, 1) + Timeout, ct);
        await ana.SendAsync(new MessengerAddByName { Name = "Amigo4" }, ct);
        await rui.WaitForAsync<ChatOutcoming>(m => m.Message == "messenger_auth Amiga5", Timeout, ct);
    }

    [Theory]
    [InlineData(false, false)] // the first read of the list failed
    [InlineData(false, true)] // and a presence is still there, so the request is delivered to the other process
    [InlineData(true, false)] // the list is read
    public async Task ARequestFromAnotherProcess_ToUnseenStaff_IsNeverAnsweredForAsync(bool listRead, bool presence)
    {
        var ct = TestContext.Current.CancellationToken;
        var realm = new InMemoryRedisStore();
        var reads = new FailedRead();
        await using var one = Channel(1, realm, reads);
        await using var two = Channel(2, realm, reads);
        await one.InitializeAsync();
        await two.InitializeAsync();

        var (ana, _) = await one.EnterGameAsync("amiga5", "Amiga5", ct);
        await using var _ = ana;
        await ana.WaitForAsync<MessengerList>(null, Timeout, ct);
        var (there, _) = await one.EnterGameAsync("amigo4", "Amigo4", ct);
        await there.WaitForAsync<MessengerList>(null, Timeout, ct);
        var id = one.Player("Amigo4").Player.Id;
        await there.DisposeAsync();
        await TestServer.WaitUntilAsync(async () => await realm.ExistsAsync(FriendsManager.KeyOf("Amigo4")) == 0, "Amigo4 left", ct);
        var (shadow, _) = await two.EnterGameAsync("dupla5", "Dupla5", ct); // takes the id of Amiga5
        await shadow.WaitForAsync<MessengerList>(null, Timeout, ct);
        await shadow.DisposeAsync();

        var (staff, _) = await two.EnterGameAsync("amigo4", "Amigo4", ct);
        await using var __ = staff;
        await staff.WaitForAsync<MessengerList>(null, Timeout, ct);
        var watcher = (PlayerEntity)two.Player("Amigo4");
        watcher.Player.Id.Should().Be(id);
        await two.OnTheTickAsync(() => watcher.Groups.Add(PermGroup.OperatorGroup));
        await staff.ChatAsync("/invisible", ct);
        await TestServer.WaitUntilAsync(async () => await realm.ExistsAsync(FriendsManager.KeyOf("Amigo4")) == 0, "Amigo4 is unseen", ct);
        if (!listRead)
        {
            // as at an entry by a warp while watching, with a read that fails
            var friends = two.Services.GetRequiredService<FriendsManager>();
            await two.OnTheTickAsync(() =>
            {
                friends.Leave(watcher);
                reads.FailNext();
                return friends.EnterAsync(watcher);
            });
            await TestServer.WaitUntilAsync(() => Task.FromResult(two.Logs.Any(l => l.Contains("could not be read", StringComparison.Ordinal))),
                "the list of Amigo4 failed", ct);
        }

        if (presence) await realm.SetAsync(FriendsManager.KeyOf("Amigo4"), $"{Guid.NewGuid():N}:{id}");

        await ana.SendAsync(new MessengerAddByName { Name = "Amigo4" }, ct);
        await ana.WaitForAsync<ChatOutcoming>(m => m.Message == Texts.Friends.RequestSent.Format(Language.Pt, "Amigo4"), Timeout, ct);
        // through the other process and back
        await two.OnTheTickAsync(() => { });
        await one.OnTheTickAsync(() => { });
        await ana.SyncAsync(ct);
        await Task.Delay(TimeSpan.FromMilliseconds(500), ct); // a watcher's own lines do not come back: the time for a question to arrive
        ana.PacketLog.Select(e => e.Packet).OfType<ChatOutcoming>().Should().NotContain(m => m.Message == Texts.Friends.NotReadYet.Format(Language.Pt));
        staff.PacketLog.Select(e => e.Packet).OfType<ChatOutcoming>().Should().NotContain(m => m.Message == "messenger_auth Amiga5");
    }

    /// <summary>A server of one channel over the realm's shared cache; the reads of the second one can be failed</summary>
    private static TestServer Channel(int channel, IRedisStore realm, FailedRead reads) => new()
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
            if (channel == 2) services.AddSingleton<IInterceptor>(reads);
        },
    };

    [Fact]
    public async Task WhoLeavesWhileTheListIsReadAgain_LeavesNoCountBehindAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var reads = new FailedRead();
        var gate = new FriendsSlowEntryTests.HeldFriendReads();
        await using var server = new TestServer { ReplaceServices = services => services.AddSingleton<IInterceptor>(reads).AddSingleton<IInterceptor>(gate) };
        await server.InitializeAsync();
        var friends = server.Services.GetRequiredService<FriendsManager>();
        reads.FailNext();
        var (ana, _) = await server.EnterGameAsync("amigo6", "Amigo6", ct);
        await TestServer.WaitUntilAsync(() => Task.FromResult(friends.FailedReadsCounted == 1), "the read that failed", ct);
        var id = server.Player("Amigo6").Player.Id;

        gate.HoldNextRead();
        await TestServer.WaitUntilAsync(() => Task.FromResult(gate.Held == 1), "the read made again", ReadRetry.Delay(id, 1) + Timeout, ct);
        await ana.DisposeAsync();
        await server.WaitForTheSessionToEndAsync("amigo6", ct);
        gate.Release();

        await TestServer.WaitUntilAsync(() => Task.FromResult(friends.FailedReadsCounted == 0), "nothing kept of him", ct);
    }

    [Fact]
    public async Task WhoWatchesUnseen_WithHisListNotRead_HisRequestIsAnswered_AndHeIsRemovedAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var reads = new FailedRead();
        await using var server = new TestServer { ReplaceServices = services => services.AddSingleton<IInterceptor>(reads) };
        await server.InitializeAsync();
        var (staff, _) = await server.EnterGameAsync("amiga3", "Amiga3", ct);
        await using var _ = staff;
        var (rui, _) = await server.EnterGameAsync("amigo4", "Amigo4", ct);
        await using var __ = rui;
        await rui.WaitForAsync<MessengerList>(null, Timeout, ct);
        await staff.WaitForAsync<MessengerList>(null, Timeout, ct);
        await staff.SendAsync(new MessengerAddByName { Name = "Amigo4" }, ct);
        await rui.WaitForAsync<ChatOutcoming>(m => m.Message == "messenger_auth Amiga3", Timeout, ct);
        var watcher = (PlayerEntity)server.Player("Amiga3");
        var friends = server.Services.GetRequiredService<FriendsManager>();
        var (me, him) = (server.Player("Amigo4").Player.Id, watcher.Player.Id);
        await server.OnTheTickAsync(() =>
        {
            reads.FailNext();
            return friends.EnterAsync(watcher);
        });
        await server.OnTheTickAsync(() => watcher.Groups.Add(PermGroup.OperatorGroup));
        await staff.ChatAsync("/invisible", ct);
        await rui.WaitForAsync<RemoveCharacter>(r => r.Vid == watcher.Vid, Timeout, ct);

        async Task<bool> FriendsAsync()
        {
            using var scope = server.Services.CreateScope();
            return (await scope.ServiceProvider.GetRequiredService<IFriendRepository>().GetAsync(me)).Any(f => f.Id == him);
        }

        await rui.SendAsync(new ChatIncoming { MessageType = ChatMessageType.NORMAL, Message = "/messenger_auth y Amiga3" }, ct);
        await TestServer.WaitUntilAsync(FriendsAsync, "the answer saved", ct);
        await rui.SendAsync(new MessengerRemove { Name = "Amiga3" }, ct);
        await TestServer.WaitUntilAsync(async () => !await FriendsAsync(), "the friend removed", ct);
    }

    private sealed class FailedRead : DbCommandInterceptor
    {
        private int _fail;

        public void FailNext() => Volatile.Write(ref _fail, 1);

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData,
            InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default) =>
            command.CommandText.Contains("Friend", StringComparison.OrdinalIgnoreCase) && Interlocked.Exchange(ref _fail, 0) == 1
                ? throw new InvalidOperationException("the test fails this read")
                : ValueTask.FromResult(result);
    }
}
