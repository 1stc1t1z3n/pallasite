using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Pallasite.API;
using Pallasite.API.Game.Types;
using Pallasite.Game;
using Pallasite.Game.Extensions;
using Pallasite.Game.Persistence;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>A server that stops with a run on, and the prizes that did not fit (docs/design/events/quiz-event.md, sections 1 and 5)</summary>
public partial class QuizTests
{
    /// <summary>Opens, takes the players in, closes the entry and asks a question; they stand on the right answer</summary>
    private static async Task AskAsync(TestServer server, HeadlessClient staff, uint keeper, CancellationToken ct,
        params (HeadlessClient Bot, string Name)[] players)
    {
        await staff.ChatAsync("/quiz open", ct);
        await SaidAsync(staff, Pt(Texts.Quiz.Opened), ct);
        foreach (var (bot, name) in players) await GoInAsync(server, bot, name, keeper, Texts.Quiz.Hello, ct);
        await staff.ChatAsync("/quiz close", ct);
        await staff.ChatAsync("/quiz question", ct);
        await SaidAsync(players[0].Bot, "Sim?", ct);
        foreach (var (_, name) in players) await StandAsync(server, name, 594, 594);
    }

    private static Task<(int X, int Y)> PositionAsync(TestServer server, string name) =>
        ReadAsync(server, () => (Of(server, name).PositionX, Of(server, name).PositionY));

    /// <summary>What the database has of him: where the next login puts him, and his swords</summary>
    private static async Task SavedAsync(TestServer server, uint id, (int X, int Y) cameFrom, int swords, CancellationToken ct)
    {
        using var scope = server.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
        var row = await db.Players.AsNoTracking().SingleAsync(x => x.Id == id, ct);
        (row.PositionX, row.PositionY).Should().Be(cameFrom, "the hall is never where a character is saved");
        (await db.Items.AsNoTracking().Where(x => x.PlayerId == id && x.ItemId == TestServer.Sword).SumAsync(x => x.Count, ct)).Should().Be(swords);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ARestart_InTheMiddleOrAfterThePrize_LeavesNoRun_AndEachLogsInWhereHeCameFromAsync(bool prized)
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new Clock();
        await using var server = await StartAsync(clock: clock);
        var staff = await EnterAsync(server, "Arbitro", ct, staff: true);
        var player = await EnterAsync(server, "Sabio7", ct);
        var keeper = await KeeperAsync(server, "Sabio7", ct);
        var cameFrom = await PositionAsync(server, "Sabio7");
        var id = await ReadAsync(server, () => Of(server, "Sabio7").Player.Id);
        await AskAsync(server, staff, keeper, ct, (player, "Sabio7"));
        if (prized)
        {
            await AdvanceAsync(server, clock, 30);
            await staff.ChatAsync($"/quiz prize {TestServer.Sword} 1", ct);
            await staff.ChatAsync("/quiz confirm", ct);
            await SaidAsync(staff, Texts.Quiz.Given.Format(Language.Pt, 1, 0), ct);
        }

        await server.RestartAsync();
        await player.DisposeAsync();
        await staff.DisposeAsync();

        await SavedAsync(server, id, cameFrom, prized ? 1 : 0, ct);
        // there is no run to take up again: nothing to ask, to confirm or to end, and no second prize
        await using var again = await EnterAsync(server, "Arbitro", ct, staff: true);
        await using var back = await EnterAsync(server, "Sabio7", ct);
        (await PositionAsync(server, "Sabio7")).Should().Be(cameFrom);
        await server.OnTheTickAsync(() => Service(server).Current.Should().BeNull());
        await again.ChatAsync("/quiz confirm", ct);
        await SaidAsync(again, Pt(Texts.Quiz.NotOpen), ct);
        (await SwordsAsync(server, "Sabio7")).Should().Be(prized ? 1 : 0);
    }

    [Fact]
    public async Task AFullBag_LosesNothing_AndTheNextConfirmationReachesOnlyHimAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new Clock();
        await using var server = await StartAsync(clock: clock);
        await using var staff = await EnterAsync(server, "Arbitro", ct, staff: true);
        await using var room = await EnterAsync(server, "Folgado", ct);
        await using var full = await EnterAsync(server, "Cheio", ct);
        var keeper = await KeeperAsync(server, "Folgado", ct);
        await AskAsync(server, staff, keeper, ct, (room, "Folgado"), (full, "Cheio"));
        await AdvanceAsync(server, clock, 30);
        await server.OnTheTickAsync(() => Of(server, "Cheio").Bag.Sealed = true); // a bag that takes no new item

        await staff.ChatAsync($"/quiz prize {TestServer.Sword} 1", ct);
        await staff.ChatAsync("/quiz confirm", ct);
        await SaidAsync(full, Pt(Texts.Quiz.PrizeNoRoom), ct);
        await SaidAsync(staff, Texts.Quiz.Given.Format(Language.Pt, 1, 1), ct);
        await SaidAsync(staff, Pt(Texts.Quiz.ConfirmAgain), ct);
        (await SwordsAsync(server, "Cheio")).Should().Be(0);

        await server.OnTheTickAsync(() => Of(server, "Cheio").Bag.Sealed = false);
        await staff.ChatAsync("/quiz confirm", ct);
        await SaidAsync(full, Pt(Texts.Quiz.PrizeWon), ct);
        await SaidAsync(staff, Texts.Quiz.Given.Format(Language.Pt, 1, 0), ct);
        (await SwordsAsync(server, "Cheio")).Should().Be(1);
        (await SwordsAsync(server, "Folgado")).Should().Be(1, "who had it gets no second one");
        await staff.ChatAsync("/quiz confirm", ct);
        await SaidAsync(staff, Pt(Texts.Quiz.NothingToConfirm), ct);
    }

    [Fact]
    public async Task TheHighestCountOfTheOperator_BoundsThePrizeAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new Clock();
        await using var server = await StartAsync(clock: clock);
        server.Services.GetRequiredService<IOptions<GameOptions>>().Value.Quiz.MaxPrizeCount = 3;
        await using var staff = await EnterAsync(server, "Arbitro", ct, staff: true);
        await using var player = await EnterAsync(server, "Sabio8", ct);
        var keeper = await KeeperAsync(server, "Sabio8", ct);
        await AskAsync(server, staff, keeper, ct, (player, "Sabio8"));
        await AdvanceAsync(server, clock, 30);
        var name = server.Services.GetRequiredService<IItemManager>().GetItem(TestServer.StackPotion)!.TranslatedName;

        await staff.ChatAsync($"/quiz prize {TestServer.StackPotion} 4", ct);
        await SaidAsync(staff, Texts.Quiz.BadCount.Format(Language.Pt, 3), ct);
        await staff.ChatAsync($"/quiz prize {TestServer.StackPotion} 3", ct);
        await SaidAsync(staff, Texts.Quiz.Offer.Format(Language.Pt, $"{name} x3", 1, 3), ct);
    }
}
