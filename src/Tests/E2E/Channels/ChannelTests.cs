using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API;
using Pallasite.API.Packets;
using Pallasite.HeadlessClient;
using Pallasite;
using Xunit;

namespace E2E;

/// <summary>C1a: the channel the client is told it is on, and where each channel registers its maps in the shared cache</summary>
public sealed class ChannelTests
{
    private static TestServer Server(int id) => new()
    {
        RemoteMaps = ["metin2_remote"],
        Configuration = new Dictionary<string, string?>
        {
            ["Hosting:ChannelId"] = id.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["Game:Channels:0:Id"] = "1", ["Game:Channels:0:Name"] = "CH1",
            ["Game:Channels:1:Id"] = "2", ["Game:Channels:1:Name"] = "CH2",
        },
    };

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task TheClientIsToldTheChannelOfTheProcess_AndTheMapsAreRegisteredUnderIt(int id)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = Server(id);
        await server.InitializeAsync();

        var (bot, _) = await server.EnterGameAsync("canal" + id, "Canal" + id, ct);
        await using var _b = bot;

        bot.PacketLog.Should().Contain(e => e.Packet is Channel && ((Channel)e.Packet).ChannelNo == id);
        var cache = server.Services.GetRequiredService<ICacheManager>();
        (await cache.ExistsAsync($"ch{id}:maps:{TestServer.MapName}")).Should().Be(1);
        (await cache.ExistsAsync($"maps:{TestServer.MapName}")).Should().Be(id == 1 ? 1 : 0, "only channel 1 keeps writing the key of the version before channels");
    }

    [Fact]
    public async Task ACoreThatTellsItsMapOnTheOldTopic_IsHeardByChannel1Only_AndEachChannelHearsItsOwn()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var one = Server(1);
        await using var two = Server(2);
        await one.InitializeAsync();
        await two.InitializeAsync();
        const string remote = "metin2_remote";
        var remoteOne = (Pallasite.Game.World.RemoteMap)one.World.GetMapByName(remote)!;
        var remoteTwo = (Pallasite.Game.World.RemoteMap)two.World.GetMapByName(remote)!;

        await one.Services.GetRequiredService<ICacheManager>().PublishAsync("maps", remote + " 127.0.0.1:14000");
        await two.Services.GetRequiredService<ICacheManager>().PublishAsync("maps", remote + " 127.0.0.1:14000");
        await TestServer.WaitUntilAsync(() => Task.FromResult(remoteOne.Port == 14000), "channel 1 hears the old topic", ct);
        await Task.Delay(200, ct);
        remoteTwo.Port.Should().Be(0, "a second channel never read the old topic");

        await two.Services.GetRequiredService<ICacheManager>().PublishAsync("ch2:maps", remote + " 127.0.0.1:14002");
        await TestServer.WaitUntilAsync(() => Task.FromResult(remoteTwo.Port == 14002), "channel 2 hears its own topic", ct);
        remoteOne.Port.Should().Be(14000, "what channel 2 says does not reach channel 1");
    }

    [Fact]
    public async Task ACoreThatIsNotTheEntryOfItsChannel_StartsAllTheSame()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer
        {
            Configuration = new Dictionary<string, string?>
            {
                ["Hosting:ChannelId"] = "1", ["Game:Channels:0:Id"] = "1", ["Game:Channels:0:Name"] = "CH1", ["Game:Channels:0:Port"] = "1",
            },
        };
        await server.InitializeAsync();

        var (bot, _) = await server.EnterGameAsync("nucleo", "Nucleo", ct);
        await using var _b = bot;
        bot.PacketLog.Should().Contain(e => e.Packet is Channel && ((Channel)e.Packet).ChannelNo == 1);
    }

    [Fact]
    public async Task AFullChannel_SaysSo_RefusesTheNewcomer_AndLetsBackWhoLostTheConnectionAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer
        {
            Configuration = new Dictionary<string, string?>
            {
                ["Game:Channels:0:Id"] = "1", ["Game:Channels:0:Name"] = "CH1", ["Game:Channels:0:MaxPlayers"] = "1",
            },
        };
        await server.InitializeAsync();
        var state = server.Services.GetRequiredService<Pallasite.Game.Channels.ChannelState>();
        (await HeadlessClient.CheckStatusAsync(server.Game, cancellationToken: ct)).Should().ContainSingle()
            .Which.Status.Should().Be(Pallasite.API.Game.Types.EServerStatus.ONLINE);

        var (first, _) = await server.EnterGameAsync("cheio1", "Cheio1", ct);
        await TestServer.WaitUntilAsync(() => Task.FromResult(state.Count == 1), "one player counted", ct);
        (await HeadlessClient.CheckStatusAsync(server.Game, cancellationToken: ct)).Single().Status
            .Should().Be(Pallasite.API.Game.Types.EServerStatus.ONLINE_FULL);

        var refused = async () => await server.EnterGameAsync("cheio2", "Cheio2", ct);
        (await refused.Should().ThrowAsync<InvalidOperationException>("the channel is full")).WithMessage("*FULL*");
        state.Count.Should().Be(1, "a refused login is not counted");

        await first.DisposeAsync(); // lost connection
        await TestServer.WaitUntilAsync(() => Task.FromResult(state.Count == 0), "the connection ended", ct);
        var (second, _) = await server.EnterGameAsync("cheio2", "Cheio2", ct);
        await using var _s = second;
        await TestServer.WaitUntilAsync(() => Task.FromResult(state.Count == 1), "the second counted", ct);

        // the first one comes back: its place was kept, though the channel is full again
        var (back, _) = await server.EnterGameAsync("cheio1", "Cheio1", ct);
        await using var _b = back;
        state.Count.Should().Be(2);
    }

    [Fact]
    public async Task AStartRefusedAtItsSecondMap_GivesBackTheFirstMapAndTheCoreLeaseAsync()
    {
        const string second = "metin2_map_b1";
        var channel = Pallasite.Game.Channels.ChannelInfo.Default;
        var (firstKey, secondKey) = (channel.OwnerKey(TestServer.MapName), channel.OwnerKey(second));
        ICacheManager cache = null!;
        var firstTaken = false;
        var coreTaken = false;
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var other = Task.CompletedTask;
        await using var server = new TestServer
        {
            MoreMaps = [$"{second} 0 0 4 4"],
            BeforeStart = services =>
            {
                cache = services.GetRequiredService<ICacheManager>();
                var core = $"core:alive:127.0.0.1:{services.GetRequiredService<Microsoft.Extensions.Options.IOptionsMonitor<HostingOptions>>().Get(HostingOptions.MODE_GAME).Port}";
                other = Task.Run(async () =>
                {
                    // another process that holds the second map and lives: it renews its claim, each time for longer
                    for (var seconds = 60; !stop.IsCancellationRequested; seconds++)
                    {
                        await cache.SetAsync(secondKey, "other", TimeSpan.FromSeconds(seconds));
                        firstTaken |= await cache.ExistsAsync(firstKey) == 1;
                        coreTaken |= await cache.Shared.ExistsAsync(core) == 1;
                        await Task.Delay(100);
                    }

                    coreTaken &= await cache.Shared.ExistsAsync(core) == 0; // and it is gone at the end
                });
            },
        };

        var start = async () => await server.InitializeAsync();
        (await start.Should().ThrowAsync<Pallasite.Game.FatalLoadException>()).WithMessage($"*holds the map {second}*");
        await server.EndFailedStartAsync();
        await stop.CancelAsync();
        await other;

        firstTaken.Should().BeTrue("the first map was claimed before the refusal");
        (await cache.ExistsAsync(firstKey)).Should().Be(0);
        coreTaken.Should().BeTrue("the core lease was taken, and given back");
        (await cache.GetAsync<string>(secondKey)).Should().Be("other");
    }

    [Fact]
    public async Task WithNothingWritten_TheChannelIs1()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer();
        await server.InitializeAsync();

        var (bot, _) = await server.EnterGameAsync("canal0", "Canal0", ct);
        await using var _b = bot;

        bot.PacketLog.Should().Contain(e => e.Packet is Channel && ((Channel)e.Packet).ChannelNo == 1);
    }
}
