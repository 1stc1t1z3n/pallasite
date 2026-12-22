using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API;
using Pallasite.API.Packets;
using Pallasite.HeadlessClient;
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
