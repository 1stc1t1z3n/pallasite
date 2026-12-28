using System.Collections.Concurrent;
using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.World;
using Pallasite.API.Game.Types;
using Pallasite.API.Packets;
using Pallasite.API.Packets.Friends;
using Pallasite.Caching.InMemory;
using Pallasite.Game;
using Pallasite.Game.Extensions;
using Pallasite.Game.Friends;
using Pallasite.Game.Persistence;
using Xunit;

namespace Game.Tests;

/// <summary>S2-61: the rules of the friends list, with two cores that share a cache and a database</summary>
public sealed class FriendsTests : IAsyncLifetime
{
    private readonly InMemoryRedisStore _shared = new();
    private readonly FakeRepository _repository = new();
    private readonly FakeTimeProvider _time = new();
    private readonly FriendsOptions _options = new() { MaxFriends = 3, RequestSeconds = 60, RequestsPerMinute = 4, MaxPendingPerTarget = 2 };
    private readonly List<FriendsManager> _managers = [];

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public ValueTask DisposeAsync()
    {
        foreach (var manager in _managers) manager.Dispose();
        return ValueTask.CompletedTask;
    }

    private sealed class FakeRepository : IFriendRepository
    {
        private readonly object _lock = new();
        private readonly HashSet<(uint, uint)> _rows = [];
        public readonly Dictionary<uint, string> Names = [];

        public Task<FriendEntry[]> GetAsync(uint playerId, CancellationToken token = default)
        {
            lock (_lock)
            {
                return Task.FromResult(_rows.Where(r => r.Item1 == playerId).OrderBy(r => r.Item2)
                    .Select(r => new FriendEntry(r.Item2, Names[r.Item2], _rows.Contains((r.Item2, playerId)))).ToArray());
            }
        }

        public Task<bool> ListsAsync(uint owner, uint friend, CancellationToken token = default)
        {
            lock (_lock) return Task.FromResult(_rows.Contains((owner, friend)));
        }

        public Task<FriendEntry?> FindCharacterAsync(string name, CancellationToken token = default)
        {
            lock (_lock)
            {
                var found = Names.FirstOrDefault(n => n.Value.Equals(name, StringComparison.OrdinalIgnoreCase));
                return Task.FromResult<FriendEntry?>(found.Value is null ? null : new FriendEntry(found.Key, found.Value));
            }
        }

        public Task<bool> AddAsync(uint playerId, uint friendId, int maxFriends, CancellationToken token = default)
        {
            lock (_lock)
            {
                var rows = new[] { (playerId, friendId), (friendId, playerId) }.Where(r => !_rows.Contains(r)).ToArray();
                if (rows.Length == 0 || rows.Any(r => _rows.Count(x => x.Item1 == r.Item1) >= maxFriends))
                {
                    return Task.FromResult(false);
                }

                foreach (var row in rows) _rows.Add(row);
                return Task.FromResult(true);
            }
        }

        public Task RemoveAsync(uint playerId, uint friendId, CancellationToken token = default)
        {
            lock (_lock) _rows.Remove((playerId, friendId));
            return Task.CompletedTask;
        }

        public bool Has(uint playerId, uint friendId)
        {
            lock (_lock) return _rows.Contains((playerId, friendId));
        }

        public void Link(uint a, uint b)
        {
            lock (_lock)
            {
                _rows.Add((a, b));
                _rows.Add((b, a));
            }
        }
    }

    /// <summary>One core: its manager, and the players in it</summary>
    private sealed class Core
    {
        public required FriendsManager Manager { get; init; }
        public readonly Dictionary<string, Bot> Players = new(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>A player of a core: what the server sent to it is kept</summary>
    private sealed class Bot
    {
        public required IPlayerEntity Entity { get; init; }
        public readonly ConcurrentQueue<object> Sent = new();
        public IEnumerable<string> Chat => Sent.OfType<ChatOutcoming>().Select(c => c.Message);
        public IEnumerable<string> Commands => Sent.OfType<ChatOutcoming>()
            .Where(c => c.MessageType == ChatMessageType.COMMAND).Select(c => c.Message);
        public IEnumerable<string> Logins => Sent.OfType<MessengerLogin>().Select(c => c.Name);
        public IEnumerable<string> Logouts => Sent.OfType<MessengerLogout>().Select(c => c.Name);
        public MessengerList? List => Sent.OfType<MessengerList>().LastOrDefault();
    }

    private async Task<Core> NewCoreAsync(IRedisStore? shared = null)
    {
        var cache = Substitute.For<ICacheManager>();
        cache.Shared.Returns(shared ?? _shared);
        cache.Server.Returns(new InMemoryRedisStore());
        var services = new ServiceCollection().AddSingleton<IFriendRepository>(_repository).BuildServiceProvider();
        var world = Substitute.For<IWorld>();
        var manager = new FriendsManager(NullLogger<FriendsManager>.Instance, cache,
            services.GetRequiredService<IServiceScopeFactory>(),
            Options.Create(new GameOptions { Friends = _options }), world, null, _time);
        var core = new Core { Manager = manager };
        world.GetPlayer(Arg.Any<string>()).Returns(call => core.Players.GetValueOrDefault(call.Arg<string>())?.Entity);
        world.GetPlayerByPid(Arg.Any<uint>()).Returns(call =>
            core.Players.Values.FirstOrDefault(p => p.Entity.Player.Id == call.Arg<uint>())?.Entity);
        await manager.LoadAsync();
        _managers.Add(manager);
        return core;
    }

    private Bot Add(Core core, uint id, string name, BlockMode block = BlockMode.None)
    {
        _repository.Names[id] = name;
        var connection = Substitute.For<IGameConnection>();
        var bot = new Bot { Entity = Substitute.For<IPlayerEntity>() };
        connection.When(c => c.Send(Arg.Any<MessengerList>())).Do(call => bot.Sent.Enqueue(call.Arg<MessengerList>()));
        connection.When(c => c.Send(Arg.Any<MessengerLogin>())).Do(call => bot.Sent.Enqueue(call.Arg<MessengerLogin>()));
        connection.When(c => c.Send(Arg.Any<MessengerLogout>())).Do(call => bot.Sent.Enqueue(call.Arg<MessengerLogout>()));
        connection.When(c => c.Send(Arg.Any<ChatOutcoming>())).Do(call => bot.Sent.Enqueue(call.Arg<ChatOutcoming>()));
        connection.Locale.Returns("en");
        bot.Entity.Connection.Returns(connection);
        bot.Entity.Player.Returns(new PlayerData { Id = id, Name = name, BlockMode = (byte)block });
        bot.Entity.Name.Returns(name);
        core.Players[name] = bot;
        return bot;
    }

    private static async Task<T> EventuallyAsync<T>(Func<T> read, Func<T, bool> done)
    {
        var until = DateTime.UtcNow.AddSeconds(5);
        var value = read();
        while (!done(value) && DateTime.UtcNow < until)
        {
            await Task.Delay(10, TestContext.Current.CancellationToken);
            value = read();
        }

        return value;
    }

    private static async Task EnterAsync(Core core, Bot bot) => await core.Manager.EnterAsync(bot.Entity);

    [Fact]
    public async Task Ask_Accept_BothSidesHaveTheFriend_AndTheOneAskedWasQuestionedAsync()
    {
        var core = await NewCoreAsync();
        var ana = Add(core, 1, "Ana");
        var rui = Add(core, 2, "Rui");
        await EnterAsync(core, ana);
        await EnterAsync(core, rui);

        await core.Manager.AskByNameAsync(ana.Entity, "rui");
        ana.Chat.Should().Contain("Friend request sent to Rui.");
        rui.Commands.Should().Contain("messenger_auth Ana");

        await core.Manager.AnswerAsync(rui.Entity, true, "Ana");

        _repository.Has(1, 2).Should().BeTrue();
        _repository.Has(2, 1).Should().BeTrue();
        ana.Logins.Should().Contain("Rui");
        rui.Logins.Should().Contain("Ana");
    }

    [Fact]
    public async Task Refusal_TellsTheOneWhoAsked_AndSavesNothingAsync()
    {
        var core = await NewCoreAsync();
        var ana = Add(core, 1, "Ana");
        var rui = Add(core, 2, "Rui");
        await EnterAsync(core, ana);
        await EnterAsync(core, rui);
        await core.Manager.AskByNameAsync(ana.Entity, "Rui");

        await core.Manager.AnswerAsync(rui.Entity, false, "Ana");

        ana.Chat.Should().Contain("Rui refused your friend request.");
        _repository.Has(1, 2).Should().BeFalse();
    }

    [Fact]
    public async Task BlockedTarget_IsNeverAsked_AndTheOneWhoAskedReadsTheSameAsForNoAnswerAsync()
    {
        var core = await NewCoreAsync();
        var ana = Add(core, 1, "Ana");
        var rui = Add(core, 2, "Rui", BlockMode.FriendInvite);
        await EnterAsync(core, ana);
        await EnterAsync(core, rui);

        await core.Manager.AskByNameAsync(ana.Entity, "Rui");

        rui.Commands.Should().NotContain(c => c.StartsWith("messenger_auth"));
        ana.Chat.Should().Contain("Friend request sent to Rui.", "the same line as for any request");
        _time.Advance(TimeSpan.FromSeconds(61));
        (await EventuallyAsync(() => ana.Chat.ToArray(), c => c.Contains("Rui did not answer your friend request.")))
            .Should().Contain("Rui did not answer your friend request.", "and later what a request nobody answered gets");
    }

    [Fact]
    public async Task SecondRequestToTheSamePlayer_WhileTheFirstWaits_IsRefusedAsync()
    {
        var core = await NewCoreAsync();
        var ana = Add(core, 1, "Ana");
        var rui = Add(core, 2, "Rui");
        await EnterAsync(core, ana);
        await EnterAsync(core, rui);

        await core.Manager.AskByNameAsync(ana.Entity, "Rui");
        await core.Manager.AskByNameAsync(ana.Entity, "Rui");

        ana.Chat.Should().Contain("You already asked Rui: wait for the answer.");
        rui.Commands.Count(c => c.StartsWith("messenger_auth")).Should().Be(1);
    }

    [Fact]
    public async Task Requests_AboveThePace_AreRefusedAsync()
    {
        var core = await NewCoreAsync();
        var ana = Add(core, 1, "Ana");
        await EnterAsync(core, ana);
        for (uint i = 0; i < 6; i++) Add(core, 10 + i, "Amigo" + i);

        for (var i = 0; i < 6; i++) await core.Manager.AskByNameAsync(ana.Entity, "Amigo" + i);

        ana.Chat.Count(c => c == "Friend request sent to Amigo0.").Should().Be(1);
        ana.Chat.Should().Contain("You are sending friend requests too fast. Wait a moment.");
        ana.Chat.Count(c => c.StartsWith("Friend request sent")).Should().Be(_options.RequestsPerMinute);
    }

    /// <summary>Three a minute with four allowed, for ten minutes: the pace is per minute and starts over, however long the player goes on</summary>
    [Fact]
    public async Task Requests_BelowThePace_AreNeverTooFastAsync()
    {
        var core = await NewCoreAsync();
        var ana = Add(core, 1, "Ana");
        await EnterAsync(core, ana);
        for (var i = 0; i < 30; i++)
        {
            await core.Manager.AskByNameAsync(ana.Entity, "Ninguem" + i);
            _time.Advance(TimeSpan.FromSeconds(20));
        }

        ana.Chat.Should().NotContain("You are sending friend requests too fast. Wait a moment.");
    }

    [Fact]
    public async Task ManyAskers_OfOnePlayer_OnlyTheFirstFewAreQuestionedAsync()
    {
        var core = await NewCoreAsync();
        var target = Add(core, 1, "Alvo");
        await EnterAsync(core, target);
        var askers = new List<Bot>();
        for (uint i = 0; i < 4; i++)
        {
            var asker = Add(core, 10 + i, "Pede" + i);
            await EnterAsync(core, asker);
            askers.Add(asker);
            await core.Manager.AskByNameAsync(asker.Entity, "Alvo");
        }

        target.Commands.Count(c => c.StartsWith("messenger_auth")).Should().Be(_options.MaxPendingPerTarget);
        askers.All(a => a.Chat.Any(c => c.StartsWith("Friend request sent"))).Should().BeTrue("nobody learns it was dropped");
    }

    [Fact]
    public async Task FullList_RefusesTheAsker_AndIsSilentForTheOneAskedAsync()
    {
        var core = await NewCoreAsync();
        var ana = Add(core, 1, "Ana");
        var rui = Add(core, 2, "Rui");
        for (uint i = 0; i < 3; i++)
        {
            Add(core, 20 + i, "Cheio" + i);
            _repository.Link(1, 20 + i);
        }

        for (uint i = 0; i < 3; i++) _repository.Link(2, 30 + i);
        for (uint i = 0; i < 3; i++) _repository.Names[30 + i] = "Outro" + i;
        await EnterAsync(core, ana);
        await EnterAsync(core, rui);

        await core.Manager.AskByNameAsync(ana.Entity, "Rui");
        ana.Chat.Should().Contain("Your friends list is full (3).");

        var zoe = Add(core, 3, "Zoe");
        await EnterAsync(core, zoe);
        await core.Manager.AskByNameAsync(zoe.Entity, "Rui");
        rui.Commands.Should().NotContain(c => c.StartsWith("messenger_auth"), "its list is full");
    }

    [Fact]
    public async Task Request_Expires_AndAnAnswerAfterItIsRefusedAsync()
    {
        var core = await NewCoreAsync();
        var ana = Add(core, 1, "Ana");
        var rui = Add(core, 2, "Rui");
        await EnterAsync(core, ana);
        await EnterAsync(core, rui);
        await core.Manager.AskByNameAsync(ana.Entity, "Rui");

        _time.Advance(TimeSpan.FromSeconds(61));
        await core.Manager.AnswerAsync(rui.Entity, true, "Ana");

        rui.Chat.Should().Contain("That friend request no longer exists.");
        _repository.Has(1, 2).Should().BeFalse();
    }

    [Fact]
    public async Task Remove_TakesTheFriendOffTheListOfWhoRemovedOnlyAsync()
    {
        var core = await NewCoreAsync();
        var ana = Add(core, 1, "Ana");
        var rui = Add(core, 2, "Rui");
        _repository.Link(1, 2);
        await EnterAsync(core, ana);
        await EnterAsync(core, rui);

        await core.Manager.RemoveAsync(ana.Entity, "RUI");

        _repository.Has(1, 2).Should().BeFalse();
        _repository.Has(2, 1).Should().BeTrue("the other list is the other player's");
    }

    [Fact]
    public async Task AskedSelf_UnknownOrOffline_OrAlreadyAFriend_GetTheirTextAsync()
    {
        var core = await NewCoreAsync();
        var ana = Add(core, 1, "Ana");
        var rui = Add(core, 2, "Rui");
        _repository.Link(1, 2);
        await EnterAsync(core, ana);
        await EnterAsync(core, rui);

        await core.Manager.AskByNameAsync(ana.Entity, "Ana");
        await core.Manager.AskByNameAsync(ana.Entity, "Ninguem");
        await core.Manager.AskByNameAsync(ana.Entity, "Rui");

        ana.Chat.Should().Contain("You cannot add yourself.")
            .And.Contain("There is no character called Ninguem.")
            .And.Contain("Rui is already your friend.");
    }

    // ---- two cores ----------------------------------------------------------------------------------------

    [Fact]
    public async Task TwoCores_TheListShowsWhoIsOnlineOnTheOtherCoreAsync()
    {
        var a = await NewCoreAsync();
        var b = await NewCoreAsync();
        var ana = Add(a, 1, "Ana");
        var rui = Add(b, 2, "Rui");
        Add(b, 3, "Off");
        _repository.Link(1, 2);
        _repository.Link(1, 3);
        await EnterAsync(b, rui);

        await EnterAsync(a, ana);

        ana.List!.Friends.Should().BeEquivalentTo(new[]
        {
            new MessengerFriend { Name = "Rui", State = MessengerState.Online },
            new MessengerFriend { Name = "Off", State = MessengerState.None }
        });
    }

    [Fact]
    public async Task TwoCores_AFriendEntersAndLeaves_TheOtherSeesItAsync()
    {
        var a = await NewCoreAsync();
        var b = await NewCoreAsync();
        var ana = Add(a, 1, "Ana");
        var rui = Add(b, 2, "Rui");
        _repository.Link(1, 2);
        await EnterAsync(a, ana);

        await EnterAsync(b, rui);
        (await EventuallyAsync(() => ana.Logins.ToArray(), l => l.Length > 0)).Should().Contain("Rui");

        b.Manager.Leave(rui.Entity);
        (await EventuallyAsync(() => ana.Logouts.ToArray(), l => l.Length > 0)).Should().Contain("Rui");
    }

    [Fact]
    public async Task AnAnswer_ShowsTheAskerOnlineByHisCharacterId_NotByAVidAsync()
    {
        var core = await NewCoreAsync();
        var ana = Add(core, 1, "Ana");
        var rui = Add(core, 2, "Rui");
        await EnterAsync(core, ana);
        await EnterAsync(core, rui);
        await core.Manager.AskByNameAsync(ana.Entity, "Rui");
        core.Players.Remove("Ana"); // gone from here, and her presence with her
        await _shared.DelAsync("friends:online:ana");

        await core.Manager.AnswerAsync(rui.Entity, true, "Ana");

        rui.Logins.Should().BeEmpty("nobody with her id is in the game");
    }

    [Fact]
    public async Task AStaffMemberWhoWatches_OnOffOnAtOnce_EndsOfflineToHisFriendsAsync()
    {
        TaskCompletionSource<string>? slow = null;
        var store = Substitute.For<IRedisStore>();
#pragma warning disable CA2012 // NSubstitute takes the ValueTask to hand it out, one a call
        store.SetAsync(Arg.Any<string>(), Arg.Any<object>(), Arg.Any<TimeSpan>())
            .Returns(_ => slow is null ? ValueTask.FromResult("OK") : new ValueTask<string>(slow.Task));
#pragma warning restore CA2012
        var core = await NewCoreAsync(store);
        var ana = Add(core, 1, "Ana");
        var rui = Add(core, 2, "Rui");
        _repository.Link(1, 2);
        await EnterAsync(core, ana);
        await EnterAsync(core, rui);
        ana.Sent.Clear();

        slow = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously); // the login is written slowly
        core.Manager.SetUnseen(rui.Entity, true);
        core.Manager.SetUnseen(rui.Entity, false);
        core.Manager.SetUnseen(rui.Entity, true);
        slow.SetResult("OK");

        var told = await EventuallyAsync(() => ana.Sent.ToArray(), s => s.Length >= 3);
        told.Should().HaveCount(3);
        told[^1].Should().BeOfType<MessengerLogout>("the last thing he did was to begin watching");
    }

    /// <summary>What says a player is online is needed for as long as he plays: the whispers of the other cores read it</summary>
    [Fact]
    public async Task ThePresenceOfWhoPlays_ComesBackAfterTheCacheFailedAndLostItAsync()
    {
        var failing = false;
        var store = Substitute.For<IRedisStore>();
#pragma warning disable CA2012 // NSubstitute takes the ValueTask to hand it out, one a call
        store.Subscribe().Returns(_ => _shared.Subscribe());
        store.SetAsync(Arg.Any<string>(), Arg.Any<object>(), Arg.Any<TimeSpan>())
            .Returns(c => _shared.SetAsync(c.Arg<string>(), c.ArgAt<object>(1), c.Arg<TimeSpan>()));
        store.SetIfAbsentAsync(Arg.Any<string>(), Arg.Any<object>(), Arg.Any<TimeSpan>())
            .Returns(c => _shared.SetIfAbsentAsync(c.Arg<string>(), c.ArgAt<object>(1), c.Arg<TimeSpan>()));
        store.ExpireIfEqualsAsync(Arg.Any<string>(), Arg.Any<object>(), Arg.Any<TimeSpan>())
            .Returns(c => failing ? throw new IOException("the cache is down") : _shared.ExpireIfEqualsAsync(c.Arg<string>(), c.ArgAt<object>(1), c.Arg<TimeSpan>()));
#pragma warning restore CA2012
        var core = await NewCoreAsync(store);
        await EnterAsync(core, Add(core, 1, "Ana"));
        var hidden = Add(core, 2, "Rui");
        await EnterAsync(core, hidden);
        core.Manager.SetUnseen(hidden.Entity, true);

        failing = true;
        await Task.Delay(50, TestContext.Current.CancellationToken); // the loop waits for its timer
        _time.Advance(TimeSpan.FromSeconds(_options.PresenceSeconds / 2.0));
        await Task.Delay(100, TestContext.Current.CancellationToken);
        await _shared.DelAllAsync("friends:online:*");
        failing = false;

        var back = false;
        for (var i = 0; i < 50 && !back; i++)
        {
            _time.Advance(TimeSpan.FromSeconds(_options.PresenceSeconds / 2.0));
            await Task.Delay(20, TestContext.Current.CancellationToken);
            back = await _shared.ExistsAsync(FriendsManager.KeyOf("Ana")) == 1;
        }

        back.Should().BeTrue();
        (await _shared.ExistsAsync(FriendsManager.KeyOf("Rui"))).Should().Be(0, "he is offline to his friends");
    }

    [Fact]
    public async Task TwoCores_AFriendWhoWarpedToAnotherCore_IsNotShownAsGoneAsync()
    {
        var a = await NewCoreAsync();
        var b = await NewCoreAsync();
        var c = await NewCoreAsync();
        var ana = Add(a, 1, "Ana");
        var rui = Add(b, 2, "Rui");
        _repository.Link(1, 2);
        await EnterAsync(a, ana);
        await EnterAsync(b, rui);
        (await EventuallyAsync(() => ana.Logins.ToArray(), l => l.Length > 0)).Should().Contain("Rui");

        // the same character enters core C before core B tells it left
        var warped = Add(c, 2, "Rui");
        await EnterAsync(c, warped);
        b.Manager.Leave(rui.Entity);
        await Task.Delay(300, TestContext.Current.CancellationToken);

        ana.Logouts.Should().BeEmpty();
    }

    [Fact]
    public async Task TwoCores_AskAndAccept_AcrossCores_BothHearAsync()
    {
        var a = await NewCoreAsync();
        var b = await NewCoreAsync();
        var ana = Add(a, 1, "Ana");
        var rui = Add(b, 2, "Rui");
        await EnterAsync(a, ana);
        await EnterAsync(b, rui);

        await a.Manager.AskByNameAsync(ana.Entity, "Rui");
        (await EventuallyAsync(() => rui.Commands.ToArray(), c => c.Length > 0)).Should().Contain("messenger_auth Ana");

        await b.Manager.AnswerAsync(rui.Entity, true, "Ana");

        (await EventuallyAsync(() => ana.Logins.ToArray(), l => l.Contains("Rui"))).Should().Contain("Rui");
        rui.Logins.Should().Contain("Ana");
        _repository.Has(1, 2).Should().BeTrue();
    }

    [Fact]
    public async Task TwoCores_ARefusalReachesTheOtherCoreAsync()
    {
        var a = await NewCoreAsync();
        var b = await NewCoreAsync();
        var ana = Add(a, 1, "Ana");
        var rui = Add(b, 2, "Rui");
        await EnterAsync(a, ana);
        await EnterAsync(b, rui);
        await a.Manager.AskByNameAsync(ana.Entity, "Rui");
        await EventuallyAsync(() => rui.Commands.ToArray(), c => c.Length > 0);

        await b.Manager.AnswerAsync(rui.Entity, false, "Ana");

        (await EventuallyAsync(() => ana.Chat.ToArray(), c => c.Contains("Rui refused your friend request.")))
            .Should().Contain("Rui refused your friend request.");
    }

    // ---- what the review asked for

    [Fact]
    public async Task Removed_TheOtherOneStillListsTheFriend_ButSeesItOfflineAndHearsNothingAsync()
    {
        var core = await NewCoreAsync();
        var ana = Add(core, 1, "Ana");
        var rui = Add(core, 2, "Rui");
        _repository.Link(1, 2);
        await EnterAsync(core, ana);
        await EnterAsync(core, rui);
        rui.List!.Friends.Should().ContainSingle().Which.State.Should().Be(MessengerState.Online);

        await core.Manager.RemoveAsync(ana.Entity, "Rui");

        rui.Logouts.Should().Contain("Ana", "it is shown offline from the moment of the removal");
        _repository.Has(2, 1).Should().BeTrue("the removal is one-sided");
        var before = rui.Logins.Count();
        core.Manager.Leave(ana.Entity);
        await EnterAsync(core, ana);
        await Task.Delay(100, TestContext.Current.CancellationToken);
        rui.Logins.Count().Should().Be(before, "no notice of a player who removed this one");
        rui.Logouts.Count().Should().Be(1);

        // at login: still on the list, never online
        core.Manager.Leave(rui.Entity);
        await EnterAsync(core, rui);
        rui.List!.Friends.Should().ContainSingle().Which.Should().BeEquivalentTo(
            new MessengerFriend { Name = "Ana", State = MessengerState.None });
    }

    [Fact]
    public async Task RequestPace_IsCountedByCharacterInTheSharedCache_NotByLoginOrCoreAsync()
    {
        var a = await NewCoreAsync();
        var b = await NewCoreAsync();
        var ana = Add(a, 1, "Ana");
        for (uint i = 0; i < 6; i++) Add(a, 10 + i, "Amigo" + i);
        await EnterAsync(a, ana);
        for (var i = 0; i < 3; i++) await a.Manager.AskByNameAsync(ana.Entity, "Amigo" + i);

        // the same character logs in on another core: the count goes on
        a.Manager.Leave(ana.Entity);
        var again = Add(b, 1, "Ana");
        await EnterAsync(b, again);
        for (var i = 3; i < 6; i++) await b.Manager.AskByNameAsync(again.Entity, "Amigo" + i);

        ana.Chat.Count(c => c.StartsWith("Friend request sent")).Should().Be(3);
        again.Chat.Count(c => c.StartsWith("Friend request sent")).Should().Be(1, "4 in the minute in all");
        again.Chat.Should().Contain("You are sending friend requests too fast. Wait a moment.");
    }

    [Fact]
    public async Task OfflineCharacter_GetsTheSameAnswerAsOnlineOne_AndOnlyAnUnknownNameIsSaidSoAsync()
    {
        var core = await NewCoreAsync();
        var ana = Add(core, 1, "Ana");
        _repository.Names[7] = "Dorme"; // exists, not online
        await EnterAsync(core, ana);

        await core.Manager.AskByNameAsync(ana.Entity, "dorme");
        await core.Manager.AskByNameAsync(ana.Entity, "Ninguem");

        ana.Chat.Should().Contain("Friend request sent to Dorme.");
        ana.Chat.Should().Contain("There is no character called Ninguem.");
        _time.Advance(TimeSpan.FromSeconds(61));
        (await EventuallyAsync(() => ana.Chat.ToArray(), c => c.Contains("Dorme did not answer your friend request.")))
            .Should().Contain("Dorme did not answer your friend request.");
    }

    [Fact]
    public async Task Answer_AfterTheAskerLeft_ChangesNothingAsync()
    {
        var core = await NewCoreAsync();
        var ana = Add(core, 1, "Ana");
        var rui = Add(core, 2, "Rui");
        await EnterAsync(core, ana);
        await EnterAsync(core, rui);
        await core.Manager.AskByNameAsync(ana.Entity, "Rui");
        core.Manager.Leave(ana.Entity); // the request is withdrawn
        await Task.Delay(100, TestContext.Current.CancellationToken);

        await core.Manager.AnswerAsync(rui.Entity, true, "Ana");

        rui.Chat.Should().Contain("That friend request no longer exists.");
        _repository.Has(1, 2).Should().BeFalse();
        _repository.Has(2, 1).Should().BeFalse();
    }

    [Fact]
    public async Task Answer_AfterTheRequestExpiredInTheCache_ChangesNothingAsync()
    {
        _options.RequestSeconds = 1;
        var core = await NewCoreAsync();
        var ana = Add(core, 1, "Ana");
        var rui = Add(core, 2, "Rui");
        await EnterAsync(core, ana);
        await EnterAsync(core, rui);
        await core.Manager.AskByNameAsync(ana.Entity, "Rui");
        await Task.Delay(1_300, TestContext.Current.CancellationToken); // the key of the cache, in real time

        await core.Manager.AnswerAsync(rui.Entity, true, "Ana");

        _repository.Has(1, 2).Should().BeFalse();
    }

    [Fact]
    public async Task AskedAgainAfterNoAnswer_ShowsAsSent_ButReachesNobodyUntilTheRepeatTimeAsync()
    {
        var core = await NewCoreAsync();
        var ana = Add(core, 1, "Ana");
        var rui = Add(core, 2, "Rui");
        await EnterAsync(core, ana);
        await EnterAsync(core, rui);
        await core.Manager.AskByNameAsync(ana.Entity, "Rui");
        _time.Advance(TimeSpan.FromSeconds(61)); // no answer
        await EventuallyAsync(() => ana.Chat.ToArray(), c => c.Contains("Rui did not answer your friend request."));
        _time.Advance(TimeSpan.FromSeconds(61)); // the question of the target ended too

        await core.Manager.AskByNameAsync(ana.Entity, "Rui");

        ana.Chat.Count(c => c == "Friend request sent to Rui.").Should().Be(2);
        rui.Commands.Count(c => c.StartsWith("messenger_auth")).Should().Be(1, "the repeat is not delivered");
    }

    [Fact]
    public async Task AnAnswer_LiftsTheRepeatTime_SoAnAskerWhoWasRefusedMayTryAgainAsync()
    {
        var core = await NewCoreAsync();
        var ana = Add(core, 1, "Ana");
        var rui = Add(core, 2, "Rui");
        await EnterAsync(core, ana);
        await EnterAsync(core, rui);
        await core.Manager.AskByNameAsync(ana.Entity, "Rui");
        await core.Manager.AnswerAsync(rui.Entity, false, "Ana");

        await core.Manager.AskByNameAsync(ana.Entity, "Rui");

        rui.Commands.Count(c => c.StartsWith("messenger_auth")).Should().Be(2);
    }

    [Fact]
    public async Task AskingAgainAfterRemoving_WhenTheOtherStillListsYou_MakesTheFriendshipAgain_NoQuestionAsync()
    {
        var core = await NewCoreAsync();
        var ana = Add(core, 1, "Ana");
        var rui = Add(core, 2, "Rui");
        _repository.Link(1, 2);
        await EnterAsync(core, ana);
        await EnterAsync(core, rui);
        await core.Manager.RemoveAsync(ana.Entity, "Rui");
        var (anaLogins, ruiLogins) = (ana.Logins.Count(), rui.Logins.Count());

        await core.Manager.AskByNameAsync(ana.Entity, "Rui");

        rui.Commands.Should().NotContain(c => c.StartsWith("messenger_auth"));
        _repository.Has(1, 2).Should().BeTrue();
        _repository.Has(2, 1).Should().BeTrue();
        ana.Logins.Count().Should().Be(anaLogins + 1);
        rui.Logins.Count().Should().Be(ruiLogins + 1, "each sees the other online again");
        // and presence works both ways again
        core.Manager.Leave(rui.Entity);
        (await EventuallyAsync(() => ana.Logouts.ToArray(), l => l.Contains("Rui"))).Should().Contain("Rui");
    }

    [Fact]
    public async Task TheOneRemoved_AsksTheRemover_AsAnyRequestAsync()
    {
        var core = await NewCoreAsync();
        var ana = Add(core, 1, "Ana");
        var rui = Add(core, 2, "Rui");
        _repository.Link(1, 2);
        await EnterAsync(core, ana);
        await EnterAsync(core, rui);
        await core.Manager.RemoveAsync(ana.Entity, "Rui");

        await core.Manager.AskByNameAsync(rui.Entity, "Ana");

        ana.Commands.Should().Contain("messenger_auth Rui");
        await core.Manager.AnswerAsync(ana.Entity, true, "Rui");
        _repository.Has(1, 2).Should().BeTrue();
        rui.Logins.Should().Contain("Ana");
    }
}
