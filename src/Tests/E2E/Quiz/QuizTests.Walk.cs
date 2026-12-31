using AwesomeAssertions;
using Pallasite.API.Core.Models;
using Pallasite.Game;
using Pallasite.Game.World.Entities;
using Pallasite.API.Game.Types;
using Pallasite.Game.Dungeons;
using Pallasite.Game.Extensions;
using Pallasite.Game.Quiz;
using Pallasite.Game.World;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>More losers than one tick moves to the stands (docs/design/events/quiz-event.md, section 1)</summary>
public partial class QuizTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ManyLosers_WalkToTheStandsOverSeveralTicks_AndAStopInTheMiddleSendsAllHomeAsync(bool stop)
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new Clock();
        await using var server = await StartAsync(clock: clock);
        await using var staff = await EnterAsync(server, "Arbitro", ct, staff: true);
        var names = Enumerable.Range(0, 23).Select(i => $"Sabio{i + 10}").ToArray();
        var (winner, losers) = (names[0], names[1..]);
        var bots = new List<HeadlessClient>();
        try
        {
            foreach (var name in names) bots.Add(await EnterAsync(server, name, ct));
            var keeper = await KeeperAsync(server, winner, ct);
            var town = Of(server, winner).Map;
            await staff.ChatAsync("/quiz open", ct);
            await SaidAsync(staff, Pt(Texts.Quiz.Opened), ct);
            for (var i = 0; i < names.Length; i++) await GoInAsync(server, bots[i], names[i], keeper, Texts.Quiz.Hello, ct);
            await staff.ChatAsync("/quiz close", ct);
            await staff.ChatAsync("/quiz question", ct);
            await SaidAsync(bots[0], "Sim?", ct);
            await StandAsync(server, winner, 594, 594); // the others stay at the entry, on neither ground

            // judging and the first tick of the walk, with no turn of the world in between
            await server.OnTheTickAsync(() =>
            {
                var quiz = Service(server);
                var run = quiz.Current!;
                clock.Advance(TimeSpan.FromSeconds(25));
                quiz.Update();
                run.Players.Values.Should().Equal([Of(server, winner).Player.Id], "who is out is settled for all at the judging");

                clock.Advance(TimeSpan.FromSeconds(5));
                quiz.Update();
                losers.Count(InTheStands).Should().Be(20);
                quiz.Ask((PlayerEntity)server.Player("Arbitro")).Should().Be(Texts.Quiz.QuestionRunning);
                quiz.Skip().Should().Be(Texts.Quiz.NoQuestion);

                if (stop)
                {
                    quiz.Stop().Should().BeNull();
                    return;
                }

                // of the two still waiting one leaves the hall: he is left out
                var waiting = losers.Where(n => !InTheStands(n)).ToArray();
                Of(server, waiting[0]).LeaveCopy();
                quiz.Update();
                InTheStands(waiting[0]).Should().BeFalse();
                InTheStands(waiting[1]).Should().BeTrue();
                run.Asking.Should().BeNull();
            });

            if (stop)
            {
                for (var i = 0; i < names.Length; i++) await server.FollowWarpAsync(names[i].ToLowerInvariant(), bots[i], names[i], ct);
                await server.OnTheTickAsync(() => names.Should().OnlyContain(n => Of(server, n).Map == town));
            }
        }
        finally
        {
            foreach (var bot in bots) await bot.DisposeAsync();
        }

        bool InTheStands(string name)
        {
            var corner = DungeonManager.Corner(Service(server).Current!.Hall, 0, 0);
            var player = Of(server, name);
            // the stands of StartAsync
            return new MapArea { X = 590, Y = 610, Width = 20, Height = 4 }.Holds(player.PositionX - corner.X, player.PositionY - corner.Y);
        }
    }
}
