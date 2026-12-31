using AwesomeAssertions;
using Pallasite;
using Pallasite.API.Packets.Market;
using Pallasite.Game;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>The market's packets with the default limits of each header: who is known to send them, and the burst of requests that are not valid</summary>
public sealed class MarketLimitsTests : IAsyncLifetime
{
    private TestServer _server = null!;
    private static uint _request;

    public async ValueTask InitializeAsync()
    {
        _server = new TestServer
        {
            GameSettings = o => o.Market.Enabled = true,
            Hosting = (_, opts) => opts.PacketLimits = new PacketLimitOptions(),
        };
        await _server.InitializeAsync();
    }

    public async ValueTask DisposeAsync() => await _server.DisposeAsync();

    [Fact]
    public async Task AConnectionKnowsTheNewerPackets_OnlyAfterItSentAMarketPacket_AndGetsNoneBeforeAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (bot, _) = await _server.EnterGameAsync("knowsm", "KnowsM", ct);
        await using var _ = bot;
        var connection = (GameConnection)_server.Player("KnowsM").Connection;

        await bot.SyncAsync(ct);
        connection.KnowsNewerPackets.Should().BeFalse();
        bot.PacketLog.Any(x => x.Packet is MarketReply or MarketStatus or MarketPage or MarketQuoteResult).Should().BeFalse("nothing of the market is sent unasked");

        await bot.MarketOpenAsync(ct);

        connection.KnowsNewerPackets.Should().BeTrue();
    }

    public static TheoryData<string> Kinds => ["kind", "subtype", "zero"];

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task ABurstOfRequestsThatAreNotValid_ClosesTheConnection_AndTheNeighbourIsNotTouchedAsync(string kind)
    {
        var ct = TestContext.Current.CancellationToken;
        var neighbourName = "Neigh" + kind[..1].ToUpperInvariant();
        var floodName = "Flood" + kind[..1].ToUpperInvariant();
        var (neighbour, _) = await _server.EnterGameAsync(neighbourName.ToLowerInvariant(), neighbourName, ct);
        await using var _ = neighbour;
        var (flooder, _) = await _server.EnterGameAsync(floodName.ToLowerInvariant(), floodName, ct);
        await using var __ = flooder;

        try
        {
            for (var i = 0; i < 400; i++)
            {
                switch (kind)
                {
                    case "kind": await flooder.SendAsync(new MarketAct { Request = ++_request, Kind = 99 }, ct); break;
                    case "subtype": await flooder.SendAsync(new MarketSearch { Request = ++_request, ItemType = 255, ItemSubtype = 3 }, ct); break;
                    default: await flooder.SendAsync(new MarketQuote { Request = ++_request, Number = 0 }, ct); break;
                }
            }
        }
        catch (IOException)
        {
            // closed while still sending
        }

        await TestServer.WaitUntilAsync(
            () => Task.FromResult(_server.Logs.Any(l => l.Contains($"Closing the connection of {floodName}"))), $"the server closed the connection of {floodName}", ct);
        await neighbour.SyncAsync(ct);
        _server.Logs.Should().NotContain(l => l.Contains($"Closing the connection of {neighbourName}"));
    }
}
