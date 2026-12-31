using AwesomeAssertions;
using Pallasite.API.Game.Types.Players;
using Pallasite.API.Packets;
using Pallasite.API.Packets.Quest;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.World;
using Pallasite.Game;
using Pallasite.Game.Persistence.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>The prize of the quiz and its normal end (docs/design/events/quiz-event.md, section 1)</summary>
public partial class QuizTests
{
    private static Task<int> SwordsAsync(TestServer server, string name) => ReadAsync(server, () =>
        Of(server, name).Inventory.Items.Where(i => i.ItemId == TestServer.Sword).Sum(i => i.Count));

    private static async Task<T> ReadAsync<T>(TestServer server, Func<T> read)
    {
        T value = default!;
        await server.OnTheTickAsync(() => value = read());
        return value;
    }

    [Fact]
    public async Task ThePrize_IsShownThenConfirmed_GivenOnce_AndTheEndSendsAllHomeAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new Clock();
        await using var server = await StartAsync(clock: clock);
        await using var staff = await EnterAsync(server, "Arbitro", ct, staff: true);
        await using var winner = await EnterAsync(server, "Certo", ct);
        await using var wrong = await EnterAsync(server, "Errado", ct);
        var gone = await EnterAsync(server, "Caiu", ct);
        var keeper = await KeeperAsync(server, "Certo", ct);
        var town = Of(server, "Certo").Map;

        await staff.ChatAsync("/quiz open", ct);
        await SaidAsync(staff, Pt(Texts.Quiz.Opened), ct);
        await GoInAsync(server, winner, "Certo", keeper, Texts.Quiz.Hello, ct);
        await GoInAsync(server, wrong, "Errado", keeper, Texts.Quiz.Hello, ct);
        await GoInAsync(server, gone, "Caiu", keeper, Texts.Quiz.Hello, ct);
        await staff.ChatAsync("/quiz close", ct);
        await staff.ChatAsync($"/quiz prize {TestServer.Sword} 1", ct);
        await SaidAsync(staff, Pt(Texts.Quiz.NoJudged), ct);

        await staff.ChatAsync("/quiz question", ct);
        await SaidAsync(winner, "Sim?", ct);
        await staff.ChatAsync($"/quiz prize {TestServer.Sword} 1", ct);
        await SaidAsync(staff, Pt(Texts.Quiz.QuestionRunning), ct);
        await StandAsync(server, "Certo", 594, 594);
        await StandAsync(server, "Caiu", 594, 594);
        await StandAsync(server, "Errado", 608, 594);
        await AdvanceAsync(server, clock, 30);
        await server.OnTheTickAsync(() => Service(server).Current!.Asking.Should().BeNull());

        await staff.ChatAsync("/quiz prize 999999 1", ct);
        await SaidAsync(staff, Pt(Texts.Quiz.NoSuchItem), ct);
        await staff.ChatAsync($"/quiz prize {TestServer.Sword} 2", ct);
        await SaidAsync(staff, Texts.Quiz.BadCount.Format(Language.Pt, 1), ct);
        await staff.ChatAsync("/quiz confirm", ct);
        await SaidAsync(staff, Pt(Texts.Quiz.NothingToConfirm), ct);

        var name = server.Services.GetRequiredService<IItemManager>().GetItem(TestServer.Sword)!.TranslatedName;
        server.Services.GetRequiredService<IItemManager>().GetItem(TestServer.Sword)!.MagicItemPercentage = 100; // a prize may come with bonuses
        await staff.ChatAsync($"/quiz prize {TestServer.Sword} 1", ct);
        await SaidAsync(staff, Texts.Quiz.Offer.Format(Language.Pt, $"{name} x1", 2, 2), ct);
        (await SwordsAsync(server, "Certo")).Should().Be(0, "nothing is given before the confirmation");

        // the winners change: the confirmation shows the offer again
        await gone.DisposeAsync();
        await server.WaitForTheSessionToEndAsync("caiu", ct);
        await staff.ChatAsync("/quiz confirm", ct);
        await SaidAsync(staff, Texts.Quiz.Offer.Format(Language.Pt, $"{name} x1", 1, 1), ct);
        (await SwordsAsync(server, "Certo")).Should().Be(0);

        await staff.ChatAsync("/quiz confirm", ct);
        await staff.ChatAsync("/quiz confirm", ct); // two at once: one gives
        await SaidAsync(winner, Pt(Texts.Quiz.PrizeWon), ct);
        await SaidAsync(staff, Texts.Quiz.Given.Format(Language.Pt, 1, 0), ct);
        (await SwordsAsync(server, "Certo")).Should().Be(1);
        (await SwordsAsync(server, "Errado")).Should().Be(0);
        (await winner.WaitForAsync<SetItem>(i => i.ItemId == TestServer.Sword, HeadlessClient.DefaultTimeout, ct))
            .Bonuses.Count(b => b.BonusId != 0).Should().BeGreaterThan(0, "an event's prize draws");

        await staff.ChatAsync($"/quiz prize {TestServer.Sword} 1", ct);
        await SaidAsync(staff, Pt(Texts.Quiz.NoWinners), ct);

        await staff.ChatAsync("/quiz end", ct);
        await SaidAsync(winner, Pt(Texts.Quiz.EndsSoon), ct);
        await staff.ChatAsync($"/quiz prize {TestServer.Sword} 1", ct);
        await SaidAsync(staff, Pt(Texts.Quiz.Ending), ct);
        // the record of the staff commands (S2-122)
        await GmCommandChangeTests.SaysAsync(server, "quiz", "quiz: no quiz -> open, 0 in", ct);
        await GmCommandChangeTests.SaysAsync(server, "quiz", "-> closed, 3 in", ct);
        await GmCommandChangeTests.SaysAsync(server, "quiz", $"item {TestServer.Sword} x1 waits for 2", ct);
        await GmCommandChangeTests.SaysAsync(server, "quiz", $"prize item {TestServer.Sword} x1 reached 1 of 1", ct);
        await GmCommandChangeTests.SaysAsync(server, "quiz", ", ending", ct);
        await server.OnTheTickAsync(() => Of(server, "Certo").InQuiz.Should().BeTrue("they go home after the seconds, not at once"));
        await AdvanceAsync(server, clock, 5);
        await server.FollowWarpAsync("certo", winner, "Certo", ct);
        await server.FollowWarpAsync("errado", wrong, "Errado", ct);
        await server.OnTheTickAsync(() =>
        {
            Of(server, "Certo").Map.Should().BeSameAs(town);
            Service(server).Current.Should().BeNull();
        });
    }

    [Fact]
    public async Task AnOfferIsItsAuthors_AFullBagWaitsForTheNext_AndStaffAreNeverOnTheListAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new Clock();
        await using var server = await StartAsync(clock: clock);
        await using var staff = await EnterAsync(server, "Arbitro", ct, staff: true);
        await using var second = await EnterAsync(server, "Juiz", ct, staff: true);
        await using var room = await EnterAsync(server, "Folgado", ct);
        await using var full = await EnterAsync(server, "Cheio", ct);
        // one account, two characters: it goes in with the first, leaves, and comes back with the other while entry is open
        var one = (await server.EnterGameAsync("duplo", "Duplo1", ct)).Bot;
        var keeper = await KeeperAsync(server, "Folgado", ct);
        await staff.ChatAsync("/quiz open", ct);
        await SaidAsync(staff, Pt(Texts.Quiz.Opened), ct);
        await GoInAsync(server, room, "Folgado", keeper, Texts.Quiz.Hello, ct);
        await GoInAsync(server, full, "Cheio", keeper, Texts.Quiz.Hello, ct);
        await GoInAsync(server, staff, "Arbitro", keeper, Texts.Quiz.Hello, ct);
        await server.OnTheTickAsync(() => Of(server, "Arbitro").Groups.Add(PermGroup.OperatorGroup)); // the test's group does not come through a warp
        await one.SendAsync(new ClickNpc { Vid = keeper }, ct);
        await one.WaitForAsync<QuestScript>(s => s.Source.Contains(Pt(Texts.Quiz.Hello), StringComparison.Ordinal), Timeout, ct);
        await one.AnswerQuestAsync(0, ct);
        await server.FollowWarpAsync("duplo", one, "Duplo1", ct);
        await one.DisposeAsync();
        await server.WaitForTheSessionToEndAsync("duplo", ct);
        await using var other = (await server.EnterGameAsync("duplo", "Duplo2", ct)).Bot;
        await GoInAsync(server, other, "Duplo2", keeper, Texts.Quiz.Hello, ct);
        await server.OnTheTickAsync(() => Service(server).Current!.Players.Should().HaveCount(3, "one of each account, and no staff"));
        await server.OnTheTickAsync(() => Service(server).Current!.Players.Values.Should().NotContain(Of(server, "Duplo2").Player.Id));

        await staff.ChatAsync("/quiz close", ct);
        await staff.ChatAsync("/quiz question", ct);
        await SaidAsync(room, "Sim?", ct);
        foreach (var name in new[] { "Arbitro", "Folgado", "Cheio", "Duplo2" }) await StandAsync(server, name, 594, 594);
        await AdvanceAsync(server, clock, 30);
        await server.OnTheTickAsync(() => Of(server, "Cheio").Bag.Sealed = true); // a bag that takes no new item
        var name1 = server.Services.GetRequiredService<IItemManager>().GetItem(TestServer.Sword)!.TranslatedName;

        // the offer is its author's: another cannot confirm it, and another's offer replaces it
        await staff.ChatAsync($"/quiz prize {TestServer.Sword} 1", ct);
        await SaidAsync(staff, Texts.Quiz.Offer.Format(Language.Pt, $"{name1} x1", 2, 2), ct);
        await second.ChatAsync("/quiz confirm", ct);
        await SaidAsync(second, Pt(Texts.Quiz.NotYourOffer), ct);
        await second.ChatAsync($"/quiz prize {TestServer.Sword} 1", ct);
        await SaidAsync(staff, Pt(Texts.Quiz.OfferReplaced), ct);
        await staff.ChatAsync("/quiz confirm", ct);
        await SaidAsync(staff, Pt(Texts.Quiz.NotYourOffer), ct);
        (await SwordsAsync(server, "Folgado")).Should().Be(0);

        await second.ChatAsync("/quiz confirm", ct);
        await SaidAsync(full, Pt(Texts.Quiz.PrizeNoRoom), ct);
        await SaidAsync(second, Texts.Quiz.Given.Format(Language.Pt, 1, 1), ct);
        (await SwordsAsync(server, "Cheio")).Should().Be(0);

        // the second offer reaches only who did not have it
        await server.OnTheTickAsync(() => Of(server, "Cheio").Bag.Sealed = false);
        await staff.ChatAsync($"/quiz prize {TestServer.Sword} 1", ct);
        await SaidAsync(staff, Texts.Quiz.Offer.Format(Language.Pt, $"{name1} x1", 1, 1), ct);
        await staff.ChatAsync("/quiz confirm", ct);
        await SaidAsync(staff, Texts.Quiz.Given.Format(Language.Pt, 1, 0), ct);
        (await SwordsAsync(server, "Cheio")).Should().Be(1);
        (await SwordsAsync(server, "Folgado")).Should().Be(1);
        (await SwordsAsync(server, "Duplo2")).Should().Be(0);
        (await SwordsAsync(server, "Arbitro")).Should().Be(0);
    }
}
