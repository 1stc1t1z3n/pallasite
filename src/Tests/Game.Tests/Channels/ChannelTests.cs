using AwesomeAssertions;
using NSubstitute;
using Microsoft.Extensions.Configuration;
using Pallasite.Game;
using Pallasite.Game.Channels;
using Pallasite.Game.Extensions;

namespace Game.Tests;

/// <summary>C1a: which channel a process is, the list of the realm, and the keys each channel keeps for itself in the cache</summary>
public sealed class ChannelTests
{
    private static IConfiguration Config(params (string, string)[] values) =>
        new ConfigurationBuilder().AddInMemoryCollection(values.ToDictionary(v => v.Item1, v => (string?)v.Item2)).Build();

    private static ChannelEntry Entry(int id, string name, int port = 0, string? host = null) => new() { Id = id, Name = name, Port = port, Host = host };

    [Fact]
    public void WithNothingWritten_TheProcessIsChannel1_AsBefore()
    {
        var channel = ChannelInfo.From(Config(), null);

        (channel.Id, channel.Name, channel.MaxPlayers, channel.BusyPercent).Should().Be((1, "game", 500, 70));
        channel.Listed.Should().BeFalse();
        channel.KeepsLegacyKeys.Should().BeTrue();
    }

    [Fact]
    public void TheListGivesTheNameAndTheNumbers_AndHostingSaysWhichOne()
    {
        var list = new[] { Entry(1, "CH1"), new ChannelEntry { Id = 3, Name = "Arena", MaxPlayers = 200, BusyPercent = 50 } };

        var channel = ChannelInfo.From(Config(("Hosting:ChannelId", "3")), list);

        (channel.Id, channel.Name, channel.MaxPlayers, channel.BusyPercent, channel.Listed).Should().Be((3, "Arena", 200, 50, true));
        channel.All.Should().HaveCount(2);
    }

    [Fact]
    public void TheOldManagementKeys_StillCount_UntilHostingSaysOtherwise()
    {
        ChannelInfo.From(Config(("Management:Commands:ChannelId", "2"), ("Management:ChannelName", "Old")), null).Should().Match<ChannelInfo>(c => c.Id == 2 && c.Name == "Old");
        ChannelInfo.From(Config(("Management:Commands:ChannelId", "2"), ("Hosting:ChannelId", "4")), null).Id.Should().Be(4);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("100")]
    [InlineData("x")]
    public void ABadChannelId_StopsTheStart_WithTheKey(string said)
    {
        var act = () => ChannelInfo.From(Config(("Hosting:ChannelId", said)), null);

        act.Should().Throw<FatalLoadException>().WithMessage("*Hosting:ChannelId*");
    }

    [Fact]
    public void AnIdTheListDoesNotHave_StopsTheStart()
    {
        var act = () => ChannelInfo.From(Config(("Hosting:ChannelId", "3")), [Entry(1, "CH1"), Entry(2, "CH2")]);

        act.Should().Throw<FatalLoadException>().WithMessage("*Hosting:ChannelId 3 is not in Game:Channels*");
    }

    [Fact]
    public void ThePortOfTheList_IsTheEntryOfTheChannel_AndAnotherCoreOfItIsNotAMistake()
    {
        var channel = ChannelInfo.From(Config(("Hosting:ChannelId", "2")), [Entry(1, "CH1", 13001), Entry(2, "CH2", 13002)]);

        channel.EntryPort.Should().Be(13002);
        channel.IsEntry(13002).Should().BeTrue();
        channel.IsEntry(13003).Should().BeFalse("a second core of the channel listens elsewhere, and it starts all the same");
        ChannelInfo.From(Config(("Hosting:ChannelId", "2")), [Entry(1, "CH1"), Entry(2, "CH2")]).IsEntry(1).Should().BeTrue("no port in the list: any");
        ChannelInfo.From(Config(), null).EntryPort.Should().Be(0);
    }

    [Theory]
    [InlineData("127.0.0.1:13002", true)]
    [InlineData("127.0.0.1:13003", false)]
    [InlineData("127.0.0.1:113002", false)]
    public async Task TheEntryIsUp_WhenACoreOfTheChannelRegisteredAnAddressWithItsPortAsync(string address, bool up)
    {
        var channel = ChannelInfo.From(Config(("Hosting:ChannelId", "2")), [Entry(2, "CH2", 13002)]);
        var cache = Substitute.For<Pallasite.API.ICacheManager>();
#pragma warning disable CA2012 // NSubstitute: the value to give back, not a call to consume
        cache.KeysAsync("ch2:maps:*").Returns(new ValueTask<string[]>(["ch2:maps:a1"]));
        cache.GetAsync<string>("ch2:maps:a1").Returns(new ValueTask<string>(address));
#pragma warning restore CA2012
        using var watch = new ChannelEntryWatch(channel, cache, Microsoft.Extensions.Logging.Abstractions.NullLogger<ChannelEntryWatch>.Instance);

        (await watch.EntryIsUpAsync()).Should().Be(up);
    }

    [Fact]
    public void EachChannelHasItsOwnKeys_AndOnlyChannel1KeepsTheOldOnes()
    {
        var one = ChannelInfo.From(Config(), null);
        var two = ChannelInfo.From(Config(("Hosting:ChannelId", "2")), null);

        one.MapKey("a1").Should().Be("ch1:maps:a1");
        two.MapKey("a1").Should().Be("ch2:maps:a1");
        two.MapKeys.Should().Be("ch2:maps:*");
        two.MapsTopic.Should().NotBe(one.MapsTopic);
        one.KeepsLegacyKeys.Should().BeTrue();
        two.KeepsLegacyKeys.Should().BeFalse("a second channel never wrote the old key, and must not read or write it");
    }

    [Fact]
    public async Task AMapIsHeldByOneProcessOfAChannel_TheSecondStopsTheStartAsync()
    {
        var cache = Substitute.For<Pallasite.API.ICacheManager>();
        var channel = ChannelInfo.From(Config(("Hosting:ChannelId", "2")), null);
#pragma warning disable CA2012 // NSubstitute: the value to give back, not a call to consume
        cache.SetIfAbsentAsync("ch2:owner:a1", Arg.Any<object>(), Arg.Any<TimeSpan>()).Returns(new ValueTask<bool>(true), new ValueTask<bool>(false));
#pragma warning restore CA2012
        using var first = new MapClaims(cache, Microsoft.Extensions.Logging.Abstractions.NullLogger<MapClaims>.Instance, TimeSpan.FromMilliseconds(400));
        using var second = new MapClaims(cache, Microsoft.Extensions.Logging.Abstractions.NullLogger<MapClaims>.Instance, TimeSpan.FromMilliseconds(400));

        await first.ClaimAsync(channel, "a1");
        var act = () => second.ClaimAsync(channel, "a1");

        (await act.Should().ThrowAsync<FatalLoadException>()).WithMessage("*channel 2 holds the map a1*");
        channel.OwnerKey("a1").Should().Be("ch2:owner:a1");
    }

    /// <summary>A cache that keeps: what the claims ask of it goes to the in-memory store</summary>
    private static Pallasite.API.ICacheManager Cache(Pallasite.Caching.InMemory.InMemoryRedisStore store)
    {
        var cache = Substitute.For<Pallasite.API.ICacheManager>();
#pragma warning disable CA2012 // NSubstitute: the value to give back, not a call to consume
        cache.SetIfAbsentAsync(Arg.Any<string>(), Arg.Any<object>(), Arg.Any<TimeSpan>()).Returns(c => store.SetIfAbsentAsync(c.ArgAt<string>(0), c.ArgAt<object>(1), c.ArgAt<TimeSpan>(2)));
        cache.TimeToLiveAsync(Arg.Any<string>()).Returns(c => store.TimeToLiveAsync(c.ArgAt<string>(0)));
#pragma warning restore CA2012
        return cache;
    }

    [Fact]
    public async Task TheClaimOfADeadProcess_IsWaitedOut_WithOneLineAtTheStartAndOneAtTheEndAsync()
    {
        var store = new Pallasite.Caching.InMemory.InMemoryRedisStore();
        var channel = ChannelInfo.From(Config(("Hosting:ChannelId", "2")), null);
        await store.SetAsync(channel.OwnerKey("a1"), "dead", TimeSpan.FromSeconds(1));
        var log = new ListLogger<MapClaims>();
        using var claims = new MapClaims(Cache(store), log, TimeSpan.FromSeconds(2));

        await claims.ClaimAsync(channel, "a1");

        (await store.GetAsync<string>(channel.OwnerKey("a1"))).Should().NotBe("dead");
        log.Messages.Should().HaveCount(2);
    }

    [Fact]
    public async Task TwoStartsThatWaitForOneDeadClaim_OneTakesItAndTheOtherIsRefusedAsync()
    {
        var store = new Pallasite.Caching.InMemory.InMemoryRedisStore();
        var channel = ChannelInfo.From(Config(("Hosting:ChannelId", "2")), null);
        await store.SetAsync(channel.OwnerKey("a1"), "dead", TimeSpan.FromSeconds(1));
        using var one = new MapClaims(Cache(store), new ListLogger<MapClaims>(), TimeSpan.FromSeconds(2));
        using var two = new MapClaims(Cache(store), new ListLogger<MapClaims>(), TimeSpan.FromSeconds(2));

        Task[] claims = [one.ClaimAsync(channel, "a1"), two.ClaimAsync(channel, "a1")];
        await Task.WhenAll(claims).ContinueWith(_ => { }, TaskScheduler.Default);

        claims.Count(c => c.IsCompletedSuccessfully).Should().Be(1);
        claims.Single(c => c.IsFaulted).Exception!.InnerException.Should().BeOfType<FatalLoadException>();
    }

    [Fact]
    public async Task TheClaimOfALivingProcess_IsRefusedAsSoonAsItIsRenewedAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var store = new Pallasite.Caching.InMemory.InMemoryRedisStore();
        var channel = ChannelInfo.From(Config(("Hosting:ChannelId", "2")), null);
        var ttl = TimeSpan.FromSeconds(30);
        await store.SetAsync(channel.OwnerKey("a1"), "alive", ttl);
        using var claims = new MapClaims(Cache(store), new ListLogger<MapClaims>(), ttl);
        var waited = System.Diagnostics.Stopwatch.StartNew();

        var claim = claims.ClaimAsync(channel, "a1");
        await Task.Delay(1_500, ct);
        claim.IsCompleted.Should().BeFalse();
        await store.ExpireAsync(channel.OwnerKey("a1"), ttl);

#pragma warning disable VSTHRD003 // started above, to act while it waits
        (await FluentActions.Awaiting(() => claim).Should().ThrowAsync<FatalLoadException>()).WithMessage("*channel 2 holds the map a1*");
#pragma warning restore VSTHRD003
        waited.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task AStopWhileAClaimIsWaitedFor_EndsTheWaitAsync()
    {
        var store = new Pallasite.Caching.InMemory.InMemoryRedisStore();
        var channel = ChannelInfo.From(Config(("Hosting:ChannelId", "2")), null);
        await store.SetAsync(channel.OwnerKey("a1"), "dead", TimeSpan.FromSeconds(30));
        using var stopping = new CancellationTokenSource(500);
        var host = Substitute.For<Microsoft.Extensions.Hosting.IHostApplicationLifetime>();
        host.ApplicationStopping.Returns(stopping.Token);
        using var claims = new MapClaims(Cache(store), new ListLogger<MapClaims>(), null, host);
        var waited = System.Diagnostics.Stopwatch.StartNew();

        await FluentActions.Awaiting(() => claims.ClaimAsync(channel, "a1")).Should().ThrowAsync<OperationCanceledException>();

        waited.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task TwoChannelsOnTwoMachinesWithOnePort_EachSeesItsOwnEntryAsync()
    {
        var channel = ChannelInfo.From(Config(("Hosting:ChannelId", "2")), [Entry(1, "CH1", 13001, "10.0.0.1"), Entry(2, "CH2", 13001, "10.0.0.2")]);
        var cache = Substitute.For<Pallasite.API.ICacheManager>();
#pragma warning disable CA2012 // NSubstitute: the value to give back, not a call to consume
        cache.KeysAsync("ch2:maps:*").Returns(new ValueTask<string[]>(["ch2:maps:a1"]));
        cache.GetAsync<string>("ch2:maps:a1").Returns(new ValueTask<string>("10.0.0.1:13001"));
#pragma warning restore CA2012
        using var watch = new ChannelEntryWatch(channel, cache, Microsoft.Extensions.Logging.Abstractions.NullLogger<ChannelEntryWatch>.Instance);

        (await watch.EntryIsUpAsync()).Should().BeFalse("that address is channel 1's machine");
        channel.BelongsToAnother("10.0.0.1:13001").Should().BeTrue();
        channel.BelongsToAnother("10.0.0.2:13001").Should().BeFalse("its own core on its own machine");
    }

    [Fact]
    public async Task AClaimTakenByAnother_MakesTheMapLost_AndAnswersAgainWhenItIsFreeAsync()
    {
        var cache = Substitute.For<Pallasite.API.ICacheManager>();
        var channel = ChannelInfo.From(Config(("Hosting:ChannelId", "2")), null);
#pragma warning disable CA2012 // NSubstitute: the value to give back, not a call to consume
        cache.SetIfAbsentAsync("ch2:owner:a1", Arg.Any<object>(), Arg.Any<TimeSpan>()).Returns(new ValueTask<bool>(true), new ValueTask<bool>(false), new ValueTask<bool>(true));
        cache.ExpireIfEqualsAsync("ch2:owner:a1", Arg.Any<object>(), Arg.Any<TimeSpan>()).Returns(new ValueTask<long>(0));
#pragma warning restore CA2012
        using var claims = new MapClaims(cache, Microsoft.Extensions.Logging.Abstractions.NullLogger<MapClaims>.Instance, TimeSpan.FromHours(1));
        await claims.ClaimAsync(channel, "a1");
        claims.IsLost("a1").Should().BeFalse();

        await claims.RenewOnceAsync(); // somebody else holds it
        claims.IsLost("a1").Should().BeTrue();
        claims.Lost.Should().ContainSingle();

        await claims.RenewOnceAsync(); // it is free and taken back
        claims.IsLost("a1").Should().BeFalse();
    }

    [Fact]
    public void AHostThatIsAName_IsComparedByThePortAlone_AnIpByBoth()
    {
        var named = ChannelInfo.From(Config(("Hosting:ChannelId", "1")), [Entry(1, "CH1", 13001, "eu1.example.org"), Entry(2, "CH2", 13002, "eu2.example.org")]);
        named.BelongsToAnother("10.0.0.9:13002").Should().BeTrue("a name cannot be compared with the address a core advertises: the port speaks");
        named.BelongsToAnother("10.0.0.9:13001").Should().BeFalse();
        ChannelInfo.IsEntryAddress(Entry(2, "CH2", 13002, "eu2.example.org"), "10.0.0.9:13002", hostRequired: false).Should().BeTrue("the entry watch finds its own core");

        var ips = ChannelInfo.From(Config(("Hosting:ChannelId", "1")), [Entry(1, "CH1", 13001, "10.0.0.1"), Entry(2, "CH2", 13002, "10.0.0.2")]);
        ips.BelongsToAnother("10.0.0.9:13002").Should().BeFalse();
        ips.BelongsToAnother("10.0.0.2:13002").Should().BeTrue();
    }

    [Fact]
    public void TwoNamedHostsWithOnePort_IgnoreNothing_AndWithDifferentPortsTheOthersCoreIsIgnored()
    {
        var same = ChannelInfo.From(Config(("Hosting:ChannelId", "1")), [Entry(1, "CH1", 13001, "eu1.example.org"), Entry(2, "CH2", 13001, "eu2.example.org")]);
        same.BelongsToAnother("10.0.0.1:13001").Should().BeFalse("nothing tells the two channels apart: no check");
        same.BelongsToAnother("10.0.0.2:13001").Should().BeFalse();

        var different = ChannelInfo.From(Config(("Hosting:ChannelId", "1")), [Entry(1, "CH1", 13001, "eu1.example.org"), Entry(2, "CH2", 13002, "eu2.example.org")]);
        different.BelongsToAnother("10.0.0.2:13002").Should().BeTrue("the port of the other channel's entry");
        different.BelongsToAnother("10.0.0.1:13001").Should().BeFalse();
    }

    [Fact]
    public async Task AClaimTheCacheThrewOn_IsTriedAgain_AndIsLostIfAnotherHoldsIt_ButSeveralChannelsStopTheStartAsync()
    {
        var cache = Substitute.For<Pallasite.API.ICacheManager>();
        var one = ChannelInfo.From(Config(), null);
#pragma warning disable CA2012 // NSubstitute: the value to give back, not a call to consume
        cache.SetIfAbsentAsync("ch1:owner:a1", Arg.Any<object>(), Arg.Any<TimeSpan>())
            .Returns(ValueTask.FromException<bool>(new InvalidOperationException("away")), new ValueTask<bool>(false));
        cache.ExpireIfEqualsAsync(Arg.Any<string>(), Arg.Any<object>(), Arg.Any<TimeSpan>()).Returns(new ValueTask<long>(0));
#pragma warning restore CA2012
        using var claims = new MapClaims(cache, Microsoft.Extensions.Logging.Abstractions.NullLogger<MapClaims>.Instance, TimeSpan.FromHours(1));

        await claims.ClaimAsync(one, "a1"); // one channel: the map loads without it
        claims.IsLost("a1").Should().BeFalse();
        await claims.RenewOnceAsync(); // tried again: another process holds it
        claims.IsLost("a1").Should().BeTrue();

        var several = ChannelInfo.From(Config(), [Entry(1, "CH1"), Entry(2, "CH2")]);
        using var other = new MapClaims(cache, Microsoft.Extensions.Logging.Abstractions.NullLogger<MapClaims>.Instance, TimeSpan.FromHours(1));
#pragma warning disable CA2012
        cache.SetIfAbsentAsync("ch1:owner:b1", Arg.Any<object>(), Arg.Any<TimeSpan>()).Returns(ValueTask.FromException<bool>(new InvalidOperationException("away")));
#pragma warning restore CA2012
        var act = () => other.ClaimAsync(several, "b1");
        (await act.Should().ThrowAsync<FatalLoadException>()).WithMessage("*b1*2 channels*");
    }

    [Fact]
    public void ThePlayersRefusedOnALostMap_AreLoggedOneLineAMinute_WithTheCount()
    {
        var cache = Substitute.For<Pallasite.API.ICacheManager>();
        using var claims = new MapClaims(cache, Microsoft.Extensions.Logging.Abstractions.NullLogger<MapClaims>.Instance);
        var time = new Microsoft.Extensions.Time.Testing.FakeTimeProvider();

        claims.TryLogRefusal("a1", time, out var first).Should().BeTrue();
        first.Should().Be(1);
        time.Advance(TimeSpan.FromSeconds(10));
        claims.TryLogRefusal("a1", time, out _).Should().BeFalse();
        claims.TryLogRefusal("a1", time, out _).Should().BeFalse();
        claims.TryLogRefusal("b1", time, out _).Should().BeTrue("each map has its own line");
        time.Advance(TimeSpan.FromSeconds(55));
        claims.TryLogRefusal("a1", time, out var later).Should().BeTrue();
        later.Should().Be(3, "the three since the first line");
    }

    [Fact]
    public async Task TheClaimIsRenewedFromTheMomentItIsTaken_NotFromTheStartOfTheHostAsync()
    {
        var cache = Substitute.For<Pallasite.API.ICacheManager>();
        var channel = ChannelInfo.From(Config(), null);
#pragma warning disable CA2012 // NSubstitute: the value to give back, not a call to consume
        cache.SetIfAbsentAsync(Arg.Any<string>(), Arg.Any<object>(), Arg.Any<TimeSpan>()).Returns(new ValueTask<bool>(true));
        cache.ExpireIfEqualsAsync(Arg.Any<string>(), Arg.Any<object>(), Arg.Any<TimeSpan>()).Returns(new ValueTask<long>(1));
#pragma warning restore CA2012
        using var claims = new MapClaims(cache, Microsoft.Extensions.Logging.Abstractions.NullLogger<MapClaims>.Instance, TimeSpan.FromMilliseconds(30));

        await claims.ClaimAsync(channel, "a1"); // the host has not started: nothing called StartAsync

        var ct = TestContext.Current.CancellationToken;
        for (var i = 0; i < 100 && !cache.ReceivedCalls().Any(c => c.GetMethodInfo().Name == nameof(Pallasite.API.ICacheManager.ExpireIfEqualsAsync)); i++)
            await Task.Delay(50, ct);
        cache.ReceivedCalls().Should().Contain(c => c.GetMethodInfo().Name == nameof(Pallasite.API.ICacheManager.ExpireIfEqualsAsync));
    }

    [Fact]
    public void AnAddressThatIsTheEntryOfAnotherChannel_IsNotACoreOfThisOne_AndTheOldKeysCanBeTurnedOff()
    {
        var list = new[] { Entry(1, "CH1", 13001, "10.0.0.1"), Entry(2, "CH2", 13002, "10.0.0.2") };
        var one = ChannelInfo.From(Config(), list);

        one.BelongsToAnother("10.0.0.2:13002").Should().BeTrue();
        one.BelongsToAnother("10.0.0.1:13002").Should().BeFalse("the port is channel 2's but the machine is not");
        one.BelongsToAnother("10.0.0.1:13001").Should().BeFalse();
        one.BelongsToAnother("10.0.0.2:14000").Should().BeFalse();
        one.BelongsToAnother("nonsense").Should().BeFalse();
        ChannelInfo.From(Config(), [Entry(1, "CH1", 13001), Entry(2, "CH2", 13002)]).BelongsToAnother("10.0.0.2:13002").Should()
            .BeFalse("the list gives no host: the check is not made");
        one.WarnsOfOldKeys.Should().BeTrue();
        ChannelInfo.From(Config(("Hosting:LegacyMapKeys", "false")), list).WarnsOfOldKeys.Should().BeFalse();
        ChannelInfo.From(Config(), null).WarnsOfOldKeys.Should().BeFalse();
        one.KeepsLegacyKeys.Should().BeTrue();
        ChannelInfo.From(Config(("Hosting:LegacyMapKeys", "false")), list).KeepsLegacyKeys.Should().BeFalse();
    }

    [Fact]
    public void TheListIsBoundFromTheConfiguration_AndTheMistakesAreRefused()
    {
        var bound = Config(("Channels:0:Id", "1"), ("Channels:0:Name", "CH1"), ("Channels:0:Port", "13001"),
            ("Channels:1:Id", "2"), ("Channels:1:Name", "CH2"), ("Channels:1:MaxPlayers", "300")).Get<GameOptions>()!;

        bound.Channels.Should().HaveCount(2);
        bound.Channels[1].MaxPlayers.Should().Be(300);
        bound.Channels[0].BusyPercent.Should().Be(70);
        bound.ChannelsAreValid.Should().BeTrue();
        new GameOptions().ChannelsAreValid.Should().BeTrue("none is one channel");
        new GameOptions { Channels = [Entry(1, "a"), Entry(1, "b")] }.ChannelsAreValid.Should().BeFalse("an id twice");
        new GameOptions { Channels = [Entry(1, "")] }.ChannelsAreValid.Should().BeFalse("no name");
        new GameOptions { Channels = [new ChannelEntry { Id = 1, Name = "a", BusyPercent = 0 }] }.ChannelsAreValid.Should().BeFalse();
        new GameOptions { Channels = [Entry(100, "a")] }.ChannelsAreValid.Should().BeFalse();
    }
}
