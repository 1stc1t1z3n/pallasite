using System.Globalization;
using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Pallasite;
using Pallasite.API;
using Pallasite.API.Game.Types;
using Pallasite.API.Packets;
using Pallasite.API.Packets.Exchange;
using Pallasite.API.Packets.Party;
using Pallasite.Caching;
using Pallasite.Caching.InMemory;
using Core.Persistence;
using Pallasite.Game;
using Pallasite.Game.Channels;
using Pallasite.Game.PlayerUtils;
using Pallasite.Game.World;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>C3: <c>/channel N</c> between two servers of one realm, on one cache and one database (docs/design/channels.md)</summary>
public sealed class ChannelChangeTests : IAsyncLifetime
{
    private static readonly TimeSpan Timeout = TestServer.ConditionTimeout;

    private readonly InMemoryRedisStore _shared = new(), _server = new();
    private readonly List<HeadlessClient> _bots = [];
    private TestServer _one = null!, _two = null!;
    private int _wait;

    private TestServer Server(int channel, bool on = true, int maxOnTwo = 500) => new()
    {
        GameSettings = o =>
        {
            o.ChangeChannelInGame = on;
            o.Portals.WarpSeconds = 0;
            o.Logout = new() { Seconds = _wait, FightSeconds = _wait == 0 ? 0 : 10 };
        },
        Configuration = new Dictionary<string, string?>
        {
            ["Hosting:ChannelId"] = channel.ToString(CultureInfo.InvariantCulture),
            ["Game:Channels:0:Id"] = "1", ["Game:Channels:0:Name"] = "CH1",
            ["Game:Channels:1:Id"] = "2", ["Game:Channels:1:Name"] = "CH2",
            ["Game:Channels:1:MaxPlayers"] = maxOnTwo.ToString(CultureInfo.InvariantCulture),
        },
        ReplaceServices = services =>
        {
            services.RemoveAllKeyed<IRedisStore>(CacheStoreType.SHARED);
            services.AddKeyedSingleton<IRedisStore>(CacheStoreType.SHARED, _shared);
            services.RemoveAllKeyed<IRedisStore>(CacheStoreType.SERVER);
            services.AddKeyedSingleton<IRedisStore>(CacheStoreType.SERVER, _server);
            if (channel == 2) services.PostConfigureAll<DatabaseOptions>(o => o.ConnectionString = $"Data Source={_one.DatabaseFile}");
        },
    };

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    private async Task StartAsync(int wait = 0, int maxOnTwo = 500)
    {
        _wait = wait;
        await (_one = Server(1, maxOnTwo: maxOnTwo)).InitializeAsync();
        await (_two = Server(2, maxOnTwo: maxOnTwo)).InitializeAsync();
        await StateAsync(2, there: true);
    }

    private Task StateAsync(int channel, bool there) => TestServer.WaitUntilAsync(
        async () => (await _shared.KeysAsync($"ch{channel}:state:*")).Length == (there ? 1 : 0), $"channel {channel} open: {there}", TestContext.Current.CancellationToken);

    public async ValueTask DisposeAsync()
    {
        foreach (var bot in _bots) await bot.DisposeAsync();
        if (_two is not null) await _two.DisposeAsync(); // first: it is on the database of the other
        if (_one is not null) await _one.DisposeAsync();
    }

    private async Task<(HeadlessClient Bot, PlayerEntity Player)> EnterAsync(TestServer server, string name)
    {
        var (bot, _) = await server.EnterGameAsync("u" + name, name, TestContext.Current.CancellationToken);
        _bots.Add(bot);
        await server.WaitOnTheTickAsync(() => server.Player(name).Map is not null, name + " on the map", TestContext.Current.CancellationToken);
        return (bot, (PlayerEntity)server.Player(name));
    }

    private static Task<ChatOutcoming> SaidAsync(HeadlessClient bot, Text text, params object[] args) =>
        bot.WaitForAsync<ChatOutcoming>(c => c.Message == text.Format(Language.Pt, args), Timeout, TestContext.Current.CancellationToken);

    [Fact]
    public async Task TheChange_CountsDown_LeavesTheParty_AndHeArrivesAtTheSamePlaceWithWhatHeHadAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await StartAsync(wait: 3);
        var (bot, player) = await EnterAsync(_one, "Ana");
        var (mate, other) = await EnterAsync(_one, "Rui");
        var (third, last) = await EnterAsync(_one, "Eva");
        foreach (var (guest, body) in new[] { (bot, player), (third, last) })
        {
            await mate.SendAsync(new PartyInviteRequest { Vid = body.Vid }, ct);
            await guest.WaitForAsync<PartyInvite>(p => p.LeaderVid == other.Vid, Timeout, ct);
            await guest.SendAsync(new PartyInviteAnswer { LeaderVid = other.Vid, Accept = 1 }, ct);
        }

        await _one.WaitOnTheTickAsync(() => last.Party is not null && player.Party is not null, "in the party", ct);
        await _one.GiveItemAsync(player, TestServer.Sword);
        await _one.OnTheTickAsync(() => player.Move(TestServer.StartX + 700, TestServer.StartY + 300));

        await bot.ChatAsync("/channel", ct);
        await SaidAsync(bot, Texts.Channels.Here, 1, "CH1");
        await SaidAsync(bot, Texts.Channels.Free, 2, "CH2");
        await bot.ChatAsync("/channel 2", ct);
        await SaidAsync(bot, Texts.Commands.LeavingIn, 3);
        await bot.ChatAsync("/channel 2", ct);
        await SaidAsync(bot, Texts.Commands.LeaveCancelled);

        var asked = System.Diagnostics.Stopwatch.StartNew();
        await bot.ChatAsync("/channel 2", ct);
        await SaidAsync(bot, Texts.Channels.Going, 2);
        asked.Elapsed.Should().BeGreaterThan(TimeSpan.FromSeconds(2.5));
        await SaidAsync(bot, Texts.Party.YouLeft);
        var warp = await bot.FollowWarpAsync(Timeout, ct);

        warp.ServerPort.Should().Be((ushort)_two.Game.Port);
        await _two.WaitOnTheTickAsync(() => _two.World.GetPlayer("Ana")?.Map is not null, "on channel 2", ct);
        var there = (PlayerEntity)_two.Player("Ana");
        (there.PositionX, there.PositionY).Should().Be((TestServer.StartX + 700, TestServer.StartY + 300));
        await _two.OnTheTickAsync(() => there.Inventory.Items.Should().ContainSingle(i => i.ItemId == TestServer.Sword));
        bot.PacketLog.Last(e => e.Packet is Channel).Packet.Should().BeOfType<Channel>().Which.ChannelNo.Should().Be(2);
        await _one.OnTheTickAsync(() =>
        {
            _one.World.GetPlayer("Ana").Should().BeNull("one live copy of a character");
            other.Party!.Members.Select(m => m.Name).Should().BeEquivalentTo("Rui", "Eva");
        });
        await TestServer.WaitUntilAsync(() => Task.FromResult(_one.Services.GetRequiredService<ChannelState>().Count == 2), "his place on channel 1 is free", ct);

        // and back, with what he has now
        await bot.ChatAsync("/channel 1", ct);
        await bot.FollowWarpAsync(Timeout, ct);
        await _one.WaitOnTheTickAsync(() => _one.World.GetPlayer("Ana")?.Map is not null, "back on channel 1", ct);
        await _two.OnTheTickAsync(() => _two.World.GetPlayer("Ana").Should().BeNull());
        await _one.OnTheTickAsync(() => ((PlayerEntity)_one.Player("Ana")).Inventory.Items.Should().ContainSingle(i => i.ItemId == TestServer.Sword));
    }

    [Fact]
    public async Task WhatIsRefused_SaysWhy_AndHeStaysAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await StartAsync(maxOnTwo: 1);
        var (bot, player) = await EnterAsync(_one, "Ana");
        var (mate, other) = await EnterAsync(_one, "Rui");

        async Task IsAsync(string line, Text text, params object[] args)
        {
            await bot.ChatAsync(line, ct);
            await SaidAsync(bot, text, args);
        }

        await IsAsync("/channel x", Texts.Channels.Usage);
        await IsAsync("/channel 7", Texts.Channels.Unknown, 7);
        await IsAsync("/channel 1", Texts.Channels.Already, 1);

        await bot.SendAsync(new ExchangeRequest { Action = ExchangeAction.Start, Arg1 = other.Vid }, ct);
        await _one.WaitOnTheTickAsync(() => player.Trade is not null, "a trade", ct);
        await IsAsync("/channel 2", Texts.Travel.CloseWindow);
        await _one.OnTheTickAsync(() => player.CancelTrade(TradeEnd.Left));
        await bot.ChatAsync("/channel 2", ct);
        await bot.WaitForAsync<ChatOutcoming>(c => c.Message.StartsWith("Acabaste de fechar uma janela", StringComparison.Ordinal), Timeout, ct);

        await _one.OnTheTickAsync(() => other.Die()); // the other one: nothing of his body holds the first
        await mate.ChatAsync("/channel 2", ct);
        await SaidAsync(mate, Texts.Channels.Dead);

        var (full, _) = await EnterAsync(_two, "Eva");
        await TestServer.WaitUntilAsync(async () => await _shared.GetAsync<string>($"ch2:state:127.0.0.1:{_two.Game.Port}") == "1", "channel 2 says it has one", ct);
        await IsAsync("/channel 2", Texts.Channels.Full, 2, "CH2");
        await IsAsync("/channel", Texts.Channels.Full, 2, "CH2");
        await full.DisposeAsync();

        // on a copy
        await _one.OnTheTickAsync(() =>
        {
            var world = (World)_one.World;
            var at = (TestServer.StartX, TestServer.StartY);
            world.Enter(player.Player.Id, world.MakeCopy(TestServer.MapName, owner: -1)!, at, at).Should().NotBeNull();
            player.EnterCopy(TestServer.StartX, TestServer.StartY);
        });
        await _one.FollowWarpAsync("uAna", bot, "Ana", ct);
        await IsAsync("/channel 2", Texts.Channels.NotHere);

        await _two.DisposeAsync();
        _two = null!;
        await StateAsync(2, there: false);
        await IsAsync("/channel", Texts.Channels.Closed, 2, "CH2");
        _one.World.GetPlayer("Ana").Should().NotBeNull();
    }

    [Fact]
    public async Task OffAsItComes_ThereIsNoSuchCommandAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        new Pallasite.Game.Extensions.GameOptions().ChangeChannelInGame.Should().BeFalse();
        await (_one = Server(1, on: false)).InitializeAsync();
        var (bot, _) = await EnterAsync(_one, "Ana");

        await bot.ChatAsync("/channel 2", ct);
        await bot.WaitForAsync<ChatOutcoming>(c => c.Message.Contains("channel", StringComparison.Ordinal), Timeout, ct);
        await bot.SyncAsync(ct);
        _one.World.GetPlayer("Ana").Should().NotBeNull();
        bot.PacketLog.Should().NotContain(e => e.Packet is Warp);
    }
}
