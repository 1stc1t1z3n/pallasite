using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.World;
using Pallasite.Game;
using Pallasite.Game.Persistence;
using Pallasite.Game.Quiz;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>The prize of the quiz and its normal end (docs/design/quiz-event.md, section 1)</summary>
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

        // the mark of the given prize is in the database with the item
        var (run, account) = await ReadAsync(server, () => (Service(server).Current!.Id, Of(server, "Certo").Player.AccountId));
        using (var scope = server.Services.CreateScope())
        {
            var saved = await scope.ServiceProvider.GetRequiredService<IGameFlagRepository>().GetAllAsync(ct);
            saved.Should().ContainKey(QuizService.PaidFlag(run, account)).WhoseValue.Should().Be(1);
        }

        await staff.ChatAsync($"/quiz prize {TestServer.Sword} 1", ct);
        await SaidAsync(staff, Pt(Texts.Quiz.NoWinners), ct);

        await staff.ChatAsync("/quiz end", ct);
        await SaidAsync(winner, Pt(Texts.Quiz.EndsSoon), ct);
        await staff.ChatAsync($"/quiz prize {TestServer.Sword} 1", ct);
        await SaidAsync(staff, Pt(Texts.Quiz.Ending), ct);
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
}
