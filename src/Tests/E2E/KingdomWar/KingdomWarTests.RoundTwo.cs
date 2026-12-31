using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Combat;
using Pallasite.Game;
using Pallasite.Game.Services;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>Round two, the last boss and the winners' bonus (CG-13, KW-6)</summary>
public partial class KingdomWarTests
{
    private static List<MonsterEntity> LandMonsters(TestServer server) =>
        War(server).Current!.LandMonsters.Where(m => m.Monster?.Map is not null).Select(m => m.Monster!).ToList();

    private static void FallThrice(TestServer server, string name)
    {
        for (var fall = 0; fall < 3; fall++)
        {
            Of(server, name).Die();
            Of(server, name).Respawn(true);
        }
    }

    /// <summary>Jinno's three falls put it out of round one: the other two are in round two</summary>
    private static async Task<(HeadlessClient Red, HeadlessClient Yellow, HeadlessClient Blue)> InRoundTwoAsync(TestServer server, CancellationToken ct)
    {
        var fighters = await ThreeOnTheLandAsync(server, ct);
        await server.OnTheTickAsync(() => FallThrice(server, Blue));
        await server.WaitOnTheTickAsync(() => War(server).Current!.Round == 2 && LandMonsters(server).Count == 1, "round two and its monster", ct);
        return fighters;
    }

    /// <summary>Kills the monster of round two, a point for the killer's kingdom</summary>
    private static void KillMonster(TestServer server, string killer) => LandMonsters(server)[0].Damage(Of(server, killer), EDamageType.NORMAL, 1_000_000);

    private static (int Exp, int Drop, long Items) Rates(TestServer server, string name, MonsterEntity monster)
    {
        var player = Of(server, name);
        var drops = (DropProvider)server.Services.GetRequiredService<IDropProvider>();
        // the least of three: a lucky roll only raises it
        return (player.ScaleExperience(1000), player.WarDropBonus, Enumerable.Range(0, 3).Min(_ => (long)drops.CalculateDropPercentages(player, monster).deltaPercentage));
    }

    [Fact]
    public async Task TheFirstToTheTarget_KillsTheBoss_AndItsKingdomHasTheBonus_AlsoAfterARestartAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new Clock();
        await using var server = await StartAsync(clock: clock, roundPoints: 2);
        var staff = await OpenAsync(server, ct);
        var (red, yellow, blue) = await InRoundTwoAsync(server, ct);

        (int Exp, int Drop, long Items) before = default;
        await server.OnTheTickAsync(() =>
        {
            before = Rates(server, Red, LandMonsters(server)[0]);
            Kill(server, Red, Yellow); // a player counts too
            KillMonster(server, Red);
            PointsOf(server, EEmpire.SHINSOO).Should().Be(2);
        });
        await server.WaitOnTheTickAsync(() => War(server).Current!.Round == 3 && War(server).Current!.Boss!.Map is not null, "the boss", ct);
        await SaidAsync(red, Pt(Texts.KingdomWar.Winner, "Vermelho", 10), ct);
        await server.FollowWarpAsync("guerreiro2", yellow, Yellow, ct);

        await server.OnTheTickAsync(() => War(server).Current!.Boss!.Damage(Of(server, Red), EDamageType.NORMAL, 1_000_000));
        await SaidAsync(red, Pt(Texts.KingdomWar.BossFell, "Vermelho"), ct);
        await server.OnTheTickAsync(() =>
        {
            var after = Rates(server, Red, War(server).Current!.Boss!);
            after.Exp.Should().Be(before.Exp * 150 / 100);
            after.Drop.Should().Be(20);
            after.Items.Should().BeGreaterThan(before.Items);
            Of(server, Yellow).WarDropBonus.Should().Be(0, "the bonus is the winner's alone");
        });

        await red.DisposeAsync();
        await yellow.DisposeAsync();
        await blue.DisposeAsync();
        await staff.DisposeAsync();
        await server.RestartAsync();

        // one who was not there, made of the kingdom, after the server came back
        await using var late = await EnterAsync(server, "Guerreiro4", ct);
        await server.OnTheTickAsync(() => Of(server, "Guerreiro4").WarDropBonus.Should().Be(20));
        clock.Advance(TimeSpan.FromHours(12));
        await server.OnTheTickAsync(() =>
        {
            Of(server, "Guerreiro4").WarDropBonus.Should().Be(0, "BonusHours have passed");
            Of(server, "Guerreiro4").ScaleExperience(1000).Should().Be(before.Exp);
        });
    }

    [Fact]
    public async Task TheMonsterBurnedByOneWhoLeftTheGame_ScoresForHisKingdomAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync();
        await using var staff = await OpenAsync(server, ct);
        var (red, yellow, blue) = await InRoundTwoAsync(server, ct);
        await using var two = yellow;
        await using var three = blue;
        await server.OnTheTickAsync(() =>
        {
            var monster = LandMonsters(server)[0];
            monster.Health = 100;
            monster.StartDamageOverTime(EDamageType.FIRE, Of(server, Red), 60, 5, TimeSpan.FromSeconds(1)).Should().BeTrue();
        });
        await server.WaitOnTheTickAsync(() => LandMonsters(server)[0].Health < 100, "the first tick", ct);
        await red.DisposeAsync();

        await server.WaitOnTheTickAsync(() => PointsOf(server, EEmpire.SHINSOO) > 0, "the kill scores", ct);
    }

    [Fact]
    public async Task ABossThatFallsByNoBlowOfTheWinner_EndsTheWarAtOnceAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync();
        await using var staff = await OpenAsync(server, ct);
        var (red, yellow, blue) = await InRoundTwoAsync(server, ct);
        await using var one = red;
        await using var two = yellow;
        await using var three = blue;

        await server.OnTheTickAsync(() => FallThrice(server, Yellow));
        await server.WaitOnTheTickAsync(() => War(server).Current!.Round == 3 && War(server).Current!.Boss!.Map is not null, "the boss", ct);
        await server.OnTheTickAsync(() =>
        {
            War(server).Current!.Boss!.Damage(Of(server, "Marechal"), EDamageType.NORMAL, 1_000_000); // no fighter
            War(server).Current.Should().BeNull();
            server.Services.GetRequiredService<ServerFlags>().Get("kingdom_war_bonus_shinsoo").Should().Be(0);
        });
        await SaidAsync(red, Pt(Texts.KingdomWar.BossNobody), ct);
    }

    [Fact]
    public async Task ABossLeftStanding_GivesNothingAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new Clock();
        await using var server = await StartAsync(clock: clock);
        await using var staff = await OpenAsync(server, ct);
        var (red, yellow, blue) = await InRoundTwoAsync(server, ct);
        await using var one = red;
        await using var two = yellow;
        await using var three = blue;

        await server.OnTheTickAsync(() => KillMonster(server, Red));
        clock.Advance(TimeSpan.FromMinutes(21));
        await server.WaitOnTheTickAsync(() => War(server).Current!.Round == 3, "the one ahead at the time", ct);
        clock.Advance(TimeSpan.FromMinutes(11));
        await server.WaitOnTheTickAsync(() => War(server).Current is null, "over", ct);
        await SaidAsync(red, Pt(Texts.KingdomWar.BossStands), ct);
        await server.OnTheTickAsync(() => server.Services.GetRequiredService<ServerFlags>().Get("kingdom_war_bonus_shinsoo").Should().Be(0));
    }

    [Fact]
    public async Task TheOnlyOneLeftHasWon_AndAStopOfTheStaffGivesNothingAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync();
        await using var staff = await OpenAsync(server, ct);
        var (red, yellow, blue) = await InRoundTwoAsync(server, ct);
        await using var one = red;
        await using var two = yellow;
        await using var three = blue;

        await server.OnTheTickAsync(() => FallThrice(server, Yellow));
        await server.WaitOnTheTickAsync(() => War(server).Current!.Round == 3, "won with no point", ct);
        await SaidAsync(red, Pt(Texts.KingdomWar.Winner, "Vermelho", 10), ct);
        await server.OnTheTickAsync(() =>
        {
            War(server).Stop().Should().BeNull();
            Of(server, Red).WarDropBonus.Should().Be(0);
        });
    }

    [Fact]
    public async Task RoundTwoWithNoPoint_HasNoWinnerAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new Clock();
        await using var server = await StartAsync(clock: clock);
        await using var staff = await OpenAsync(server, ct);
        var (red, yellow, blue) = await InRoundTwoAsync(server, ct);
        await using var one = red;
        await using var two = yellow;
        await using var three = blue;

        clock.Advance(TimeSpan.FromMinutes(21));
        await server.WaitOnTheTickAsync(() => War(server).Current is null, "over", ct);
        await SaidAsync(red, Pt(Texts.KingdomWar.NoWinner), ct);
    }
}
