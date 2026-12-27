using AwesomeAssertions;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Combat;
using Pallasite.Game;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>Round one and its points (CG-13, KW-5): the weakest goes out at the target and at the time, and the cases of few kingdoms</summary>
public partial class KingdomWarTests
{
    private const string Red = "Guerreiro1", Yellow = "Guerreiro2", Blue = "Guerreiro3";

    /// <summary>One fighter of each kingdom on the Holy Land, the fighting begun</summary>
    private static async Task<(HeadlessClient Red, HeadlessClient Yellow, HeadlessClient Blue)> ThreeOnTheLandAsync(TestServer server, CancellationToken ct)
    {
        var red = await EnterAsync(server, Red, ct);
        var yellow = await EnterAsync(server, Yellow, ct, kingdom: EEmpire.CHUNJO);
        var blue = await EnterAsync(server, Blue, ct, kingdom: EEmpire.JINNO);
        var npc = await AdministratorAsync(server, Red, ct);
        await GoInAsync(server, red, Red, npc, ct);
        await GoInAsync(server, yellow, Yellow, npc, ct);
        await GoInAsync(server, blue, Blue, npc, ct);
        await OnTheLandAsync(server, EEmpire.SHINSOO, ct, (red, Red));
        await OnTheLandAsync(server, EEmpire.CHUNJO, ct, (yellow, Yellow));
        await OnTheLandAsync(server, EEmpire.JINNO, ct, (blue, Blue));
        await server.WaitOnTheTickAsync(() => War(server).Current!.Round == 1, "round one", ct);
        return (red, yellow, blue);
    }

    /// <summary>A kill through the damage path, and the victim up again, open to hits</summary>
    private static void Kill(TestServer server, string killer, string victim)
    {
        var fallen = Of(server, victim);
        fallen.Damage(Of(server, killer), EDamageType.NORMAL, 1_000_000);
        fallen.Dead.Should().BeTrue();
        fallen.Respawn(true);
        fallen.EndReviveProtection();
    }

    private static int PointsOf(TestServer server, EEmpire kingdom) => War(server).Current!.Scores.GetValueOrDefault(kingdom).Points;

    [Fact]
    public async Task AtTheTarget_TheKingdomWithTheFewestGoesOut_AndRoundTwoStartsFromZeroAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync(roundPoints: 2);
        await using var staff = await OpenAsync(server, ct);
        var (red, yellow, blue) = await ThreeOnTheLandAsync(server, ct);
        await using var one = red;
        await using var two = yellow;
        await using var three = blue;

        await server.OnTheTickAsync(() =>
        {
            Kill(server, Yellow, Red);
            PointsOf(server, EEmpire.CHUNJO).Should().Be(1, "a victim counts at least 1, whatever the table says of level 3");
            Kill(server, Red, Blue);
            Kill(server, Red, Blue);
            PointsOf(server, EEmpire.SHINSOO).Should().Be(1, "the same victim does not count again so soon");
            Kill(server, Red, Yellow);

            var run = War(server).Current!;
            run.Round.Should().Be(2);
            run.Scores.Should().BeEmpty("each round starts from 0");
            run.Grounds[EEmpire.JINNO].Out.Should().BeTrue("the fewest points");
        });
        await SaidAsync(red, Pt(Texts.KingdomWar.RoundLost, "Jinno"), ct);
        await server.FollowWarpAsync("guerreiro3", blue, Blue, ct);
        await server.WaitOnTheTickAsync(() => Of(server, Blue).Map!.Name == TestServer.MapName, "moved away", ct);
    }

    [Fact]
    public async Task AtTheTime_TheFewestGoesOut_AndAFallByNobodyCountsNothingAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new Clock();
        await using var server = await StartAsync(clock: clock);
        await using var staff = await OpenAsync(server, ct);
        var (red, yellow, blue) = await ThreeOnTheLandAsync(server, ct);
        await using var one = red;
        await using var two = yellow;
        await using var three = blue;

        await server.OnTheTickAsync(() =>
        {
            Of(server, Red).Die(); // by no hit of a fighter
            Of(server, Red).Respawn(true);
            Of(server, Red).EndReviveProtection();
            War(server).Current!.Scores.Should().BeEmpty();
            Kill(server, Blue, Red);
            clock.Advance(TimeSpan.FromSeconds(1));
            Kill(server, Yellow, Blue);
        });
        await SaidAsync(yellow, Pt(Texts.KingdomWar.Score, "Shinsoo 0, Chunjo 1, Jinno 1"), ct);
        clock.Advance(TimeSpan.FromMinutes(21));
        await server.WaitOnTheTickAsync(() => War(server).Current!.Round == 2, "round two", ct);
        await server.OnTheTickAsync(() => War(server).Current!.Grounds[EEmpire.SHINSOO].Out.Should().BeTrue("no point at all"));
    }

    [Fact]
    public async Task AKingdomThatEmpties_IsOutAtOnce_AndTheTwoGoOnAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync();
        await using var staff = await OpenAsync(server, ct);
        var (red, yellow, blue) = await ThreeOnTheLandAsync(server, ct);
        await using var one = red;
        await using var two = yellow;
        await using var three = blue;

        await server.OnTheTickAsync(() =>
        {
            for (var fall = 0; fall < 3; fall++)
            {
                Of(server, Blue).Die();
                Of(server, Blue).Respawn(true);
            }
        });

        await server.WaitOnTheTickAsync(() => War(server).Current!.Round == 2, "round two", ct);
        await SaidAsync(red, Pt(Texts.KingdomWar.Emptied, "Jinno"), ct);
    }
}
