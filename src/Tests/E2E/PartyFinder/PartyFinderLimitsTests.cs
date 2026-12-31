using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Pallasite;
using Pallasite.API.Packets.Finder;
using Pallasite.Game.PartyFinding;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>PF-06: the late clicks and the burst of invalid packets, with the default limits of each header (the other servers have none that a test reaches)</summary>
public sealed class PartyFinderLimitsTests : IAsyncLifetime
{
    private static readonly TimeSpan Timeout = HeadlessClient.DefaultTimeout;
    private static readonly FinderTarget Boss = new(0, TargetKind.Boss, "a1", "a1", TestServer.WildDog, "Boss", 40, 0, 0, 1, 8, 600, 900);
    private TestServer _server = null!;
    private static uint _request;

    public async ValueTask InitializeAsync()
    {
        _server = new TestServer
        {
            GameSettings = o => o.PartyFinder.Enabled = true,
            ReplaceServices = services => services.Replace(ServiceDescriptor.Singleton(p => PartyFinderHost.Create(p, [Boss]))),
            Hosting = (_, opts) => opts.PacketLimits = new PacketLimitOptions(),
        };
        await _server.InitializeAsync();
    }

    public async ValueTask DisposeAsync() => await _server.DisposeAsync();

    private static async Task<PartyFinderReply> ActAsync(HeadlessClient bot, FinderActKind kind, uint number, CancellationToken ct)
    {
        var request = ++_request;
        await bot.SendAsync(new PartyFinderAct { Request = request, Kind = kind, Number = number, Target = 0 }, ct);
        return await bot.WaitForAsync<PartyFinderReply>(r => r.Request == request, Timeout, ct);
    }

    /// <summary>An ask that ended, a withdraw after it, a page past a list that got shorter: gone, and the connection stays (a click every half second is what a person does)</summary>
    [Fact]
    public async Task HonestLateClicks_AreGone_AndTheConnectionStaysWithTheDefaultLimitsAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (leader, _) = await _server.EnterGameAsync("limitl", "LimitL", ct);
        await using var _ = leader;
        var (guest, _) = await _server.EnterGameAsync("limitg", "LimitG", ct);
        await using var __ = guest;
        var listed = await ActAsync(leader, FinderActKind.List, 0, ct);
        var ask = await ActAsync(guest, FinderActKind.Ask, listed.Number, ct);
        ask.Ok.Should().Be(1);
        (await ActAsync(guest, FinderActKind.Withdraw, 0, ct)).Ok.Should().Be(1);
        await Task.Delay(400, ct);

        (await ActAsync(leader, FinderActKind.Accept, ask.Number, ct)).Code.Should().Be((ushort)FinderCode.Gone); // the ask was withdrawn
        await Task.Delay(400, ct);
        (await ActAsync(leader, FinderActKind.Refuse, ask.Number, ct)).Code.Should().Be((ushort)FinderCode.Gone);
        await Task.Delay(400, ct);
        (await ActAsync(guest, FinderActKind.Withdraw, 0, ct)).Code.Should().Be((ushort)FinderCode.Gone); // nothing left to withdraw
        await Task.Delay(400, ct);
        var request = ++_request;
        await guest.SendAsync(new PartyFinderGet { Request = request, Kind = FinderGetKind.Parties, Target = 0, Page = 3 }, ct);
        (await guest.WaitForAsync<PartyFinderReply>(r => r.Request == request, Timeout, ct)).Code.Should().Be((ushort)FinderCode.Gone);

        await guest.SyncAsync(ct);
        await leader.SyncAsync(ct);
        _server.Logs.Should().NotContain(l => l.Contains("Closing the connection of LimitG") || l.Contains("Closing the connection of LimitL"));
    }

    [Fact]
    public async Task ABurstOfInvalidPackets_ClosesTheConnection_WithTheDefaultLimits_AndTheNeighbourIsNotTouchedAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (neighbour, _) = await _server.EnterGameAsync("limitn", "LimitN", ct);
        await using var _ = neighbour;
        var (flooder, _) = await _server.EnterGameAsync("limitf", "LimitF", ct);
        await using var __ = flooder;

        try
        {
            for (var i = 0; i < 400; i++)
                await flooder.SendAsync(new PartyFinderAct { Request = ++_request, Kind = (FinderActKind)99 }, ct);
        }
        catch (IOException)
        {
            // closed while still sending
        }

        await TestServer.WaitUntilAsync(
            () => Task.FromResult(_server.Logs.Any(l => l.Contains("Closing the connection of LimitF"))), "the server closed the connection of LimitF", ct);
        await neighbour.SyncAsync(ct);
        _server.Logs.Should().NotContain(l => l.Contains("Closing the connection of LimitN"));
    }
}
