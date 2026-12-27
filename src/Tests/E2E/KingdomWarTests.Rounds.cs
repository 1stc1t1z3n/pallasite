using AwesomeAssertions;
using Pallasite.API.Core.Timekeeping;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Combat;
using Pallasite.Game;
using Pallasite.Game.World.Entities;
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

            // who is out hits nobody and nothing while he waits to be moved
            var monster = War(server).Current!.LandMonsters[0].Monster!; // on the map at the end of this tick
            Of(server, Yellow).Damage(Of(server, Red), EDamageType.NORMAL, 100).Should().BeGreaterThan(0, "the two left fight on");
            Of(server, Blue).Damage(Of(server, Red), EDamageType.NORMAL, 100).Should().Be(-1, "who is out is no victim");
            Of(server, Red).Damage(Of(server, Blue), EDamageType.NORMAL, 100).Should().Be(-1);
            monster.Damage(Of(server, Blue), EDamageType.NORMAL, 100).Should().Be(-1);
            Of(server, Blue).CanHurt(monster).Should().BeFalse();
        });
        await SaidAsync(red, Pt(Texts.KingdomWar.RoundLost, "Jinno"), ct);
        await server.FollowWarpAsync("guerreiro3", blue, Blue, ct);
        await server.WaitOnTheTickAsync(() => Of(server, Blue).Map!.Name == TestServer.MapName, "moved away", ct);
    }

    [Fact]
    public async Task WhoIsOutAndWaitsToBeMoved_CannotBeHit_AndHisFallCountsNothingAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync();
        await using var staff = await OpenAsync(server, ct);
        var red = await EnterAsync(server, Red, ct);
        var yellow = await EnterAsync(server, Yellow, ct, kingdom: EEmpire.CHUNJO);
        var npc = await AdministratorAsync(server, Red, ct);
        await GoInAsync(server, red, Red, npc, ct);
        await GoInAsync(server, yellow, Yellow, npc, ct);
        // more than one tick moves
        var blue = new List<(HeadlessClient Bot, string Name)>();
        for (var i = 0; i < Pallasite.Game.Quiz.QuizService.MovedPerTick + 2; i++)
        {
            var bot = await EnterAsync(server, "Azul" + i, ct, kingdom: EEmpire.JINNO);
            await GoInAsync(server, bot, "Azul" + i, npc, ct);
            blue.Add((bot, "Azul" + i));
        }

        await OnTheLandAsync(server, EEmpire.SHINSOO, ct, (red, Red));
        await OnTheLandAsync(server, EEmpire.CHUNJO, ct, (yellow, Yellow));
        await OnTheLandAsync(server, EEmpire.JINNO, ct, [.. blue]);
        await server.WaitOnTheTickAsync(() => War(server).Current!.Round == 1, "round one", ct);

        await server.OnTheTickAsync(() =>
        {
            var war = War(server);
            var run = war.Current!;
            Kill(server, Red, Yellow);
            Kill(server, Yellow, Red);
            war.EndRoundOne(run);
            run.Grounds[EEmpire.JINNO].Out.Should().BeTrue();
            war.Update(); // one tick's move
            run.Round.Should().Be(2);
            var waiting = blue.Select(b => Of(server, b.Name)).Where(p => p.Map == run.Land && p.WarpTo is null).ToList();
            waiting.Should().NotBeEmpty("a tick moves no more than that");

            var victim = waiting[0];
            victim.EndReviveProtection();
            var pvp = server.Services.GetRequiredService<PvpManager>();
            pvp.CanAttack(Of(server, Red), victim).Should().BeFalse("who is out is no victim");
            pvp.CanAttack(victim, Of(server, Red)).Should().BeFalse();
            victim.Damage(Of(server, Red), EDamageType.NORMAL, 1_000_000).Should().Be(-1);
            victim.Dead.Should().BeFalse();
            PointsOf(server, EEmpire.SHINSOO).Should().Be(0);
        });

        foreach (var (bot, _) in blue) await bot.DisposeAsync();
        await red.DisposeAsync();
        await yellow.DisposeAsync();
    }

    [Fact]
    public async Task WhoIsOut_LosesNothingToAMonster_AndAPoisonFromBeforeDoesNoMoreAsync()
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
            var war = War(server);
            var run = war.Current!;
            var (striker, out_) = (Of(server, Red), Of(server, Blue));
            out_.EndReviveProtection();
            out_.SetPoint(EPoint.EXPERIENCE, 100);
            out_.StartDamageOverTime(EDamageType.POISON, striker, 50, 10, TimeSpan.FromSeconds(1)).Should().BeTrue();
            var poisonTick = new TickContext(server.Services.GetRequiredService<ServerClock>(), TimeSpan.FromSeconds(1), default);
            var health = out_.Health;
            out_.UpdateStatus(poisonTick);
            out_.Health.Should().BeLessThan(health, "it works while he is in");
            Kill(server, Red, Yellow);
            Kill(server, Yellow, Red);
            war.EndRoundOne(run);
            run.Grounds[EEmpire.JINNO].Out.Should().BeTrue();

            health = out_.Health;
            out_.UpdateStatus(poisonTick);
            out_.Health.Should().Be(health, "a poison of before does nothing to one who is out");

            out_.Damage(run.LandMonsters[0].Monster!, EDamageType.NORMAL, 1_000_000);
            out_.Dead.Should().BeTrue("a monster still fells him");
            out_.GetPoint(EPoint.EXPERIENCE).Should().Be(100);
            run.Scores.Should().BeEmpty();
        });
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

    [Fact]
    public async Task OnlyTheLastBlowOfAnotherKingdomCounts_AndTheLogSaysEachAsync()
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
            // a first hitter, and a second whose blow is the last
            Of(server, Red).Damage(Of(server, Yellow), EDamageType.NORMAL, 1);
            Kill(server, Blue, Red);
            (PointsOf(server, EEmpire.CHUNJO), PointsOf(server, EEmpire.JINNO)).Should().Be((0, 1));

            // poison never takes the last of the life: nobody scores while it runs
            Of(server, Red).Health = 2;
            Of(server, Red).StartDamageOverTime(EDamageType.POISON, Of(server, Yellow), 100, 3, TimeSpan.FromMilliseconds(40)).Should().BeTrue();
        });
        await server.WaitOnTheTickAsync(() => Of(server, Red).Health == 1 && !Of(server, Red).IsPoisoned, "poisoned to the last", ct);
        await server.OnTheTickAsync(() =>
        {
            Of(server, Red).Dead.Should().BeFalse();
            PointsOf(server, EEmpire.CHUNJO).Should().Be(0);
            // fire kills, and counts for who lit it
            Of(server, Red).StartDamageOverTime(EDamageType.FIRE, Of(server, Yellow), 1_000_000, 1, TimeSpan.FromSeconds(1)).Should().BeTrue();
        });
        await server.WaitOnTheTickAsync(() => Of(server, Red).Dead, "burnt", ct);
        await server.OnTheTickAsync(() =>
        {
            PointsOf(server, EEmpire.CHUNJO).Should().Be(1);
            Of(server, Red).Respawn(true);
            Of(server, Red).EndReviveProtection();

            // his third fall counts once, and he is out
            Kill(server, Blue, Yellow);
            var falls = War(server).Current!.Fighters.Values.Single(f => f.Character == Of(server, Red).Player.Id);
            falls.Falls.Should().Be(2);
            Of(server, Red).Damage(Of(server, Yellow), EDamageType.NORMAL, 1_000_000);
            (falls.Falls, falls.HasPlace).Should().Be((3, false));
            PointsOf(server, EEmpire.CHUNJO).Should().Be(1, "the same pair again so soon");
        });
        server.Logs.Should().Contain(l => l.Contains("killed", StringComparison.Ordinal) && l.Contains("1 points", StringComparison.Ordinal));
    }

    [Fact]
    public async Task TheSamePairCountsAgainAfterTheWindow_NotAMonsterNorAKingdomThatIsOut_AndEqualPointsGoByWhoReachedFirstAsync()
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
            Kill(server, Red, Blue);
            Kill(server, Red, Blue);
            PointsOf(server, EEmpire.SHINSOO).Should().Be(1, "inside the window");
            clock.Advance(TimeSpan.FromSeconds(301));
            Kill(server, Red, Yellow);
            PointsOf(server, EEmpire.SHINSOO).Should().Be(2);
        });

        // what is no fighter leaves no one behind the fall: a monster, a pet or the like
        var beast = server.SpawnMonster(TestServer.WildDog, TestServer.StartX, TestServer.StartY);
        await server.OnTheTickAsync(() =>
        {
            Of(server, Red).Damage((MonsterEntity)beast, EDamageType.NORMAL, 1_000_000);
            Of(server, Red).Dead.Should().BeTrue();
            (PointsOf(server, EEmpire.CHUNJO), PointsOf(server, EEmpire.JINNO)).Should().Be((0, 0));
            Of(server, Red).Respawn(true);
            Of(server, Red).EndReviveProtection();

            Kill(server, Yellow, Red);
            clock.Advance(TimeSpan.FromSeconds(1));
            Kill(server, Blue, Yellow); // as many as Chunjo, later (no third fall for anybody)
            (PointsOf(server, EEmpire.CHUNJO), PointsOf(server, EEmpire.JINNO)).Should().Be((1, 1));
        });

        // the round's end and the blow in one step of the tick: at the next one the kingdom that is out begins to be moved
        await server.OnTheTickAsync(() =>
        {
            clock.Advance(TimeSpan.FromMinutes(21));
            War(server).Update();
            var run = War(server).Current!;
            run.Round.Should().Be(2);
            run.Grounds[EEmpire.JINNO].Out.Should().BeTrue();
            // Jinno is out: a blow of one of its fighters who is not yet moved away counts for nobody
            Of(server, Yellow).Damage(Of(server, Blue), EDamageType.NORMAL, 1_000_000);
            run.Scores.Should().BeEmpty();
        });
        await server.FollowWarpAsync("guerreiro3", blue, Blue, ct);
        await server.WaitOnTheTickAsync(() => Of(server, Blue).Map!.Name == TestServer.MapName, "moved away, and home", ct);
        server.Logs.Should().ContainSingle(l => l.Contains("round 1 ends", StringComparison.Ordinal));
    }
}
