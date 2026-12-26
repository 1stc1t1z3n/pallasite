using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API.Game.Types.Monsters;
using Pallasite.API.Packets;
using Pallasite.Game.Persistence;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>The client is shown what each item refuses: a bound stack arrives with the bits of giving, dropping, selling, the storage and a shop; a bought one without</summary>
public sealed class BoundOnTheWireTests
{
    private const uint Refused = (uint)(EAntiFlags.GIVE | EAntiFlags.DROP | EAntiFlags.SELL | EAntiFlags.SAFEBOX | EAntiFlags.MYSHOP);

    /// <summary>The anti flags of the last SetItem of the stack of <paramref name="count"/> potions</summary>
    internal static uint? LastShown(HeadlessClient bot, byte count) =>
        bot.PacketLog.Where(e => !e.Sent && e.Packet is SetItem s && s.ItemId == TestServer.StackPotion && s.Count == count)
            .Select(e => ((SetItem)e.Packet).AntiFlags).Cast<uint?>().LastOrDefault();

    [Fact]
    public async Task ABoundStack_ArrivesWithWhatItRefuses_AndABoughtOneWithoutIt_AlsoAfterALoginAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer();
        await server.InitializeAsync();
        var (first, _) = await server.EnterGameAsync("onwire", "OnWire", ct);
        await server.GiveItemAsync(server.Player("OnWire"), TestServer.StackPotion, i => (i.Count, i.Bound) = (7, true));
        await server.GiveItemAsync(server.Player("OnWire"), TestServer.StackPotion, i => (i.Count, i.Bound) = (3, false));
        await first.SyncAsync(ct);
        LastShown(first, 7).Should().Be(Refused);
        LastShown(first, 3).Should().Be(0);

        await first.DisposeAsync();
        await TestServer.WaitUntilAsync(() => Task.FromResult(server.World.GetPlayer("OnWire") is null), "left", ct);
        await server.Services.GetRequiredService<WriteBehindQueue>().FlushAsync();
        var (again, _) = await server.EnterGameAsync("onwire", "OnWire", ct);
        await using var _ = again;
        await again.SyncAsync(ct);
        LastShown(again, 7).Should().Be(Refused, "the mark came back from the database and is shown again");
        LastShown(again, 3).Should().Be(0);
    }
}
