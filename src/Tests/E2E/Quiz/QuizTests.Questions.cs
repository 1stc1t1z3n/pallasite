using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.World;
using Pallasite.API.Packets;
using Pallasite.Game;
using Pallasite.Game.Dungeons;
using Pallasite.Game.Extensions;
using Pallasite.Game.Services;
using Pallasite.Game.World;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>The questions of the quiz (docs/design/events/quiz-event.md, section 1) and what the start asks of its ground</summary>
public partial class QuizTests
{
    private sealed class Clock : TimeProvider
    {
        private long _ahead;
        public override DateTimeOffset GetUtcNow() => base.GetUtcNow() + TimeSpan.FromTicks(Interlocked.Read(ref _ahead));
        public override long GetTimestamp() => base.GetTimestamp() + (long)((double)Interlocked.Read(ref _ahead) / TimeSpan.TicksPerSecond * TimestampFrequency);
        public void Advance(TimeSpan by) => Interlocked.Add(ref _ahead, by.Ticks);
    }

    /// <summary>Puts him on a point given in meters from the corner of the hall, as if he had walked there</summary>
    private static Task StandAsync(TestServer server, string name, int x, int y) => server.OnTheTickAsync(() =>
    {
        var at = DungeonManager.Corner(Service(server).Current!.Hall, x, y);
        Of(server, name).PlaceAt(at.X, at.Y);
    });

    /// <summary>Which ground he is on, by the areas of <see cref="StartAsync"/></summary>
    private static async Task<string> GroundAsync(TestServer server, string name)
    {
        var ground = "";
        await server.OnTheTickAsync(() =>
        {
            var corner = DungeonManager.Corner(Service(server).Current!.Hall, 0, 0);
            var options = server.Services.GetRequiredService<IOptions<GameOptions>>().Value.Quiz;
            var (x, y) = (Of(server, name).PositionX - corner.X, Of(server, name).PositionY - corner.Y);
            ground = options.AreaO.Holds(x, y) ? "O" : options.AreaX.Holds(x, y) ? "X" : options.Stands.Any(s => s.Holds(x, y)) ? "stands" : "between";
        });
        return ground;
    }

    private static Task InAsync(TestServer server, params string[] names) => server.OnTheTickAsync(() =>
        Service(server).Current!.Players.Values.Should().BeEquivalentTo(names.Select(n => Of(server, n).Player.Id)));

    private static async Task AdvanceAsync(TestServer server, Clock clock, int seconds)
    {
        await server.OnTheTickAsync(() => clock.Advance(TimeSpan.FromSeconds(seconds)));
        await server.OnTheTickAsync(() => { }); // one more turn of the world: the question has read the clock
    }

    [Fact]
    public async Task AQuestion_IsJudgedOnce_TheWrongOnesGoToTheStands_AndASkippedOneJudgesNobodyAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new Clock();
        await using var server = await StartAsync(clock: clock);
        await using var staff = await EnterAsync(server, "Arbitro", ct, staff: true);
        await using var right = await EnterAsync(server, "Certo", ct);
        await using var wrong = await EnterAsync(server, "Errado", ct);
        await using var between = await EnterAsync(server, "Meio", ct);
        var lost = await EnterAsync(server, "Caiu", ct);
        var keeper = await KeeperAsync(server, "Certo", ct);
        var town = Of(server, "Certo").Map;

        await staff.ChatAsync("/quiz question", ct);
        await SaidAsync(staff, Pt(Texts.Quiz.NotOpen), ct);
        await staff.ChatAsync("/quiz open", ct);
        await SaidAsync(staff, Pt(Texts.Quiz.Opened), ct);
        await GoInAsync(server, right, "Certo", keeper, Texts.Quiz.Hello, ct);
        await GoInAsync(server, wrong, "Errado", keeper, Texts.Quiz.Hello, ct);
        await GoInAsync(server, between, "Meio", keeper, Texts.Quiz.Hello, ct);
        await GoInAsync(server, lost, "Caiu", keeper, Texts.Quiz.Hello, ct);
        await staff.ChatAsync("/quiz question", ct);
        await SaidAsync(staff, Pt(Texts.Quiz.EntryStillOpen), ct);
        await staff.ChatAsync("/quiz close", ct);
        await staff.ChatAsync("/quiz question", ct);
        await SaidAsync(right, "Sim?", ct);
        await staff.ChatAsync("/quiz question", ct);
        await SaidAsync(staff, Pt(Texts.Quiz.QuestionRunning), ct);

        await StandAsync(server, "Certo", 594, 594);
        await StandAsync(server, "Errado", 608, 594);
        await StandAsync(server, "Meio", 601, 594);
        await StandAsync(server, "Caiu", 594, 594);
        await AdvanceAsync(server, clock, 15);
        await SaidAsync(right, Pt(Texts.Quiz.TenSeconds), ct);
        await InAsync(server, "Certo", "Errado", "Meio", "Caiu");
        await lost.DisposeAsync();
        await server.WaitForTheSessionToEndAsync("caiu", ct);

        await AdvanceAsync(server, clock, 10);
        await server.OnTheTickAsync(() => Service(server).Current!.Players.Values.Should().Equal(Of(server, "Certo").Player.Id));
        (await GroundAsync(server, "Errado")).Should().Be("X", "the wrong ones are moved at 30 s, not at the judging");
        await staff.ChatAsync("/quiz skip", ct);
        await SaidAsync(staff, Pt(Texts.Quiz.NoQuestion), ct); // a judged one cannot be taken back

        await SaidAsync(right, Texts.Quiz.Answer.Format(Language.Pt, "O", 1), ct);

        await AdvanceAsync(server, clock, 5);
        (await GroundAsync(server, "Errado")).Should().Be("stands");
        (await GroundAsync(server, "Meio")).Should().Be("stands");
        (await GroundAsync(server, "Certo")).Should().Be("O");

        // a skipped question judges nobody, though he stands where its answer would put him out
        await staff.ChatAsync("/quiz question", ct);
        await SaidAsync(right, "Sim?", ct);
        await StandAsync(server, "Certo", 608, 594);
        await AdvanceAsync(server, clock, 15); // after the warning, before the judging
        await SaidAsync(right, Pt(Texts.Quiz.TenSeconds), ct);
        await staff.ChatAsync("/quiz skip", ct);
        await SaidAsync(right, Pt(Texts.Quiz.Skipped), ct);
        await AdvanceAsync(server, clock, 40);
        await InAsync(server, "Certo");
        await staff.ChatAsync("/quiz question", ct);
        await SaidAsync(staff, Pt(Texts.Quiz.NoMoreQuestions), ct);

        // whoever lost the connection logs in where he came from
        await using var back = await EnterAsync(server, "Caiu", ct);
        await server.OnTheTickAsync(() => Of(server, "Caiu").Map.Should().BeSameAs(town));

        // a new run: nothing of the question that was on when the old one ended
        await staff.ChatAsync("/quiz stop", ct);
        await server.FollowWarpAsync("certo", right, "Certo", ct);
        await server.FollowWarpAsync("errado", wrong, "Errado", ct);
        await server.FollowWarpAsync("meio", between, "Meio", ct);
        await staff.ChatAsync("/quiz open", ct);
        await staff.ChatAsync("/quiz close", ct);
        await staff.ChatAsync("/quiz question", ct);
        await SaidAsync(staff, "Sim?", ct); // who leads from outside reads it too
        await staff.ChatAsync("/quiz stop", ct);
        await staff.ChatAsync("/quiz open", ct);
        await staff.ChatAsync("/quiz status", ct);
        await SaidAsync(staff, Texts.Quiz.Status.Format(Language.Pt, Pt(Texts.Quiz.EntryIsOpen), 0, 0), ct);
        await server.OnTheTickAsync(() => Service(server).Current!.Asking.Should().BeNull());
    }

    /// <summary>Everyone runs 250 units a second: the test server has no animation data, and without it a step is instant</summary>
    private sealed class Runs : IAnimationManager, ILoadable
    {
        public Task LoadAsync(CancellationToken token = default) => Task.CompletedTask;

        public Animation? GetAnimation(uint id, AnimationType type, AnimationSubType subType) =>
            type == AnimationType.ATTACK ? null : new Animation(1, 0, -250, 0);
    }

    [Fact]
    public async Task AWalkingPlayer_IsJudgedWhereHeIsThen_NotWhereHisWalkEndsAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new Clock();
        await using var server = await StartAsync(clock: clock,
            services: s => s.Replace(ServiceDescriptor.Singleton<IAnimationManager>(new Runs())));
        await using var staff = await EnterAsync(server, "Arbitro", ct, staff: true);
        await using var walker = await EnterAsync(server, "Andante", ct);
        var keeper = await KeeperAsync(server, "Andante", ct);
        await staff.ChatAsync("/quiz open", ct);
        await SaidAsync(staff, Pt(Texts.Quiz.Opened), ct);
        await GoInAsync(server, walker, "Andante", keeper, Texts.Quiz.Hello, ct);
        await staff.ChatAsync("/quiz close", ct);
        await staff.ChatAsync("/quiz question", ct);
        await SaidAsync(walker, "Sim?", ct);
        await StandAsync(server, "Andante", 591, 594);
        await AdvanceAsync(server, clock, 24);

        // he sets off from O to X one second before the judging: the walk ends on the wrong side, he is still on the right one
        var end = 0;
        await server.OnTheTickAsync(() =>
        {
            var player = Of(server, "Andante");
            var at = DungeonManager.Corner(Service(server).Current!.Hall, 608, 594);
            end = at.X;
            player.Goto(at.X, at.Y, ((Map)player.Map!).Clock.Now);
        });
        await AdvanceAsync(server, clock, 1);

        await server.OnTheTickAsync(() =>
        {
            Service(server).Current!.Asking!.Judged.Should().BeTrue();
            Of(server, "Andante").PositionX.Should().BeLessThan(end, "he is still on his way");
        });
        await InAsync(server, "Andante");
    }

    private sealed class WallEastOfTheStart : IMapAttributeProvider
    {
        public Task<IMapAttributeSet?> GetAttributesAsync(string mapName, Coordinates position, uint mapWidth,
            uint mapHeight, CancellationToken cancellationToken = default) => Task.FromResult<IMapAttributeSet?>(new Set());

        private sealed class Set : IMapAttributeSet
        {
            public EMapAttributes GetAttributesAt(Coordinates coords) => coords.X >= TestServer.StartX + 400 ? EMapAttributes.BLOCK : EMapAttributes.NONE;
        }
    }

    [Fact]
    public async Task AWrongGround_IsRefusedAtTheStartAsync()
    {
        await using var server = await StartAsync(services: s => s.AddSingleton<IMapAttributeProvider, WallEastOfTheStart>());
        var options = server.Services.GetRequiredService<IOptions<GameOptions>>().Value.Quiz;
        var check = () => Service(server).Validate(server.Services.GetRequiredService<IWorld>());

        await server.OnTheTickAsync(() =>
        {
            check.Should().NotThrow();

            options.AreaX = new() { X = 100_000, Y = 590, Width = 8, Height = 8 };
            check.Should().Throw<FatalLoadException>().WithMessage("*outside the map*");
            options.AreaX = new() { X = 604, Y = 590, Width = 8, Height = 8 };

            options.Entry = new() { X = (TestServer.StartX + 500 - (int)((Map)server.Services.GetRequiredService<IWorld>().GetMapByName(TestServer.MapName)!).Position.X) / 100, Y = 600 };
            check.Should().Throw<FatalLoadException>().WithMessage("*cannot be walked*");
        });
    }
}
