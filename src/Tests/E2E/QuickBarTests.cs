using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API.Packets;
using Pallasite.API.Packets.QuickBar;
using Pallasite.Game.Packets.General;
using Pallasite.Game.Persistence;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>A change of the quick bar that is refused is answered with what the server holds there, so the client shows the same</summary>
public sealed partial class QuickBarTests(TestServer server) : IClassFixture<TestServer>
{
    private static readonly TimeSpan Timeout = HeadlessClient.DefaultTimeout;
    private const byte Emotion = 3, Item = 1;
    private const byte NoSuchCell = 250, LastPlace = 31, NoSuchPlace = 32; // four pages of eight

    [Fact]
    public async Task ARefusedChange_IsAnsweredWithWhatTheServerHoldsAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (bot, _) = await server.EnterGameAsync("atalhos", "Atalhos", ct);
        await using var _ = bot;
        await bot.SendAsync(new QuickBarAdd { Position = 2, Slot = new QuickSlot { Type = Emotion, Position = 5 } }, ct);
        await bot.WaitForAsync<QuickBarAddOut>(q => q.Position == 2, Timeout, ct);
        var before = Answers(bot);

        // a thing that is not there, on a place that holds a shortcut and on an empty one
        await bot.SendAsync(new QuickBarAdd { Position = 2, Slot = new QuickSlot { Type = Item, Position = NoSuchCell } }, ct);
        await bot.SendAsync(new QuickBarAdd { Position = 4, Slot = new QuickSlot { Type = Item, Position = NoSuchCell } }, ct);
        // a place the server does not have
        await bot.SendAsync(new QuickBarAdd { Position = NoSuchPlace, Slot = new QuickSlot { Type = Emotion, Position = 5 } }, ct);
        await bot.SendAsync(new QuickBarRemove { Position = NoSuchPlace }, ct);
        await bot.SendAsync(new QuickBarSwap { Position1 = 2, Position2 = NoSuchPlace }, ct);
        await bot.SyncAsync(ct);

        Answers(bot).Skip(before.Count).Should().Equal("2 holds 3:5", "4 is empty", "32 is empty", "32 is empty", "2 holds 3:5",
            "32 is empty");
    }

    [Fact]
    public async Task AShortcutOnTheLastPlaceOfTheLastPage_IsThereAfterLoggingBackInAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (bot, _) = await server.EnterGameAsync("paginas", "Paginas", ct);
        await using (bot)
        {
            await bot.SendAsync(new QuickBarAdd { Position = LastPlace, Slot = new QuickSlot { Type = Emotion, Position = 7 } }, ct);
            await bot.WaitForAsync<QuickBarAddOut>(q => q.Position == LastPlace, Timeout, ct);
            await bot.SendAsync(new QuickBarAdd { Position = NoSuchPlace, Slot = new QuickSlot { Type = Emotion, Position = 7 } }, ct);
            await bot.WaitForAsync<QuickBarRemoveOut>(q => q.Position == NoSuchPlace, Timeout, ct);
        }

        await TestServer.WaitUntilAsync(() => Task.FromResult(server.World.GetPlayer("Paginas") is null), "he left", ct);
        await server.Services.GetRequiredService<WriteBehindQueue>().FlushAsync();
        var (again, _) = await server.EnterGameAsync("paginas", "Paginas", ct);
        await using var _ = again;
        await again.SyncAsync(ct);

        Answers(again).Should().Equal($"{LastPlace} holds 3:7");
    }

    [Fact]
    public async Task AShortcutPutOnAnotherPage_LeavesItsOldPlaceAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (bot, _) = await server.EnterGameAsync("mudar", "Mudar", ct);
        await using var _ = bot;
        await AddAsync(bot, 1, Emotion, 9, ct);
        await bot.SyncAsync(ct);
        var before = Answers(bot).Count;

        await AddAsync(bot, 25, Emotion, 9, ct);
        await AddAsync(bot, 25, Emotion, 9, ct); // on its own place again: nothing to take off
        await bot.SyncAsync(ct);

        Answers(bot).Skip(before).Should().Equal("1 is empty", "25 holds 3:9", "25 holds 3:9");
    }

    [Fact]
    public async Task ARefusedAdd_TakesNothingOffAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (bot, _) = await server.EnterGameAsync("recusar", "Recusar", ct);
        await using var _ = bot;
        await AddAsync(bot, 1, Emotion, 11, ct);
        await bot.SyncAsync(ct);
        var before = Answers(bot).Count;

        await AddAsync(bot, NoSuchPlace, Emotion, 11, ct);
        await bot.SyncAsync(ct);

        Answers(bot).Skip(before).Should().Equal("32 is empty");
        var player = server.Player("Recusar");
        (await server.ReadAsync(() => player.QuickSlotBar.Slots[1])).Should().NotBeNull();
    }

    private static Task AddAsync(HeadlessClient bot, byte place, byte type, byte value, CancellationToken ct) =>
        bot.SendAsync(new QuickBarAdd { Position = place, Slot = new QuickSlot { Type = type, Position = value } }, ct);

    private static List<string> Answers(HeadlessClient bot) => bot.PacketLog.Where(e => !e.Sent).Select(e => e.Packet switch
    {
        QuickBarAddOut add => $"{add.Position} holds {add.Slot.Type}:{add.Slot.Position}",
        QuickBarRemoveOut remove => $"{remove.Position} is empty",
        QuickBarSwapOut swap => $"{swap.Position1} and {swap.Position2} swapped",
        _ => null,
    }).OfType<string>().ToList();
}
