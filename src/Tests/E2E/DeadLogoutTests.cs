using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Pallasite.API;
using Pallasite.API.Game.Types.Combat;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Players;
using Pallasite.API.Packets;
using Pallasite.Game.Extensions;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>
/// Logging out dead settles the death as a restart on the spot: alive at the next login where he fell, the loss taken once;
/// a login before the wait is over finds him still dead for the rest of it
/// </summary>
public sealed class DeadLogoutTests
{
    private const uint Experience = 1_000;

    [Fact]
    public async Task BackWithinTheWait_HeIsStillDeadForTheRest_ThenStandsWhereHeFellAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync(hereSeconds: 8);
        var fell = await DieAndLeaveAsync(server, "cedo", "Cedo", ct);

        var (again, _) = await server.EnterGameAsync("cedo", "Cedo", ct);
        await using var _ = again;
        var back = (PlayerEntity)server.Player("Cedo");

        await again.WaitForAsync<CharacterDead>(d => d.Vid == back.Vid, HeadlessClient.DefaultTimeout, ct);
        await again.ChatAsync("/restart_here", ct);
        await again.WaitForAsync<ChatOutcoming>(c => c.Message.Contains("segundos", StringComparison.Ordinal) ||
            c.Message.Contains("seconds", StringComparison.Ordinal), HeadlessClient.DefaultTimeout, ct);
        (await server.ReadAsync(() => back.Dead)).Should().BeTrue("the wait is not over");

        await TestServer.WaitUntilAsync(async () => await server.ReadAsync(() => !back.Dead), "up when the wait ends", ct);
        await server.OnTheTickAsync(() =>
        {
            (back.PositionX, back.PositionY).Should().Be(fell.At);
            back.Health.Should().Be(PlayerConstants.RESPAWN_HEALTH);
            back.ReviveProtected.Should().BeTrue();
            back.GetPoint(EPoint.EXPERIENCE).Should().Be(Experience - fell.Loss, "taken at the logout, and only then");
        });
    }

    [Fact]
    public async Task BackAfterTheWait_HeIsAliveWhereHeFell_AndASecondRelogTakesNothingMoreAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync(hereSeconds: 1);
        var fell = await DieAndLeaveAsync(server, "tarde", "Tarde", ct);
        await Task.Delay(TimeSpan.FromSeconds(2.2), ct);

        for (var login = 0; login < 2; login++)
        {
            var (again, _) = await server.EnterGameAsync("tarde", "Tarde", ct);
            var back = (PlayerEntity)server.Player("Tarde");
            await server.OnTheTickAsync(() =>
            {
                back.Dead.Should().BeFalse();
                (back.PositionX, back.PositionY).Should().Be(fell.At);
                back.Health.Should().BeGreaterThanOrEqualTo((int)PlayerConstants.RESPAWN_HEALTH);
                back.ReviveProtected.Should().Be(login == 0, "the protection after a restart, once (this server gives none on entering)");
                back.GetPoint(EPoint.EXPERIENCE).Should().Be(Experience - fell.Loss);
            });
            await LeaveAsync(server, again, "Tarde", ct);
        }
    }

    /// <summary>A death with a longer wait than the server's own (a war's) keeps it through the relog</summary>
    [Fact]
    public async Task ALongerWaitOfTheDeath_IsKeptThroughTheRelogAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync(hereSeconds: 30);
        await DieAndLeaveAsync(server, "longe", "Longe", ct);
        server.Services.GetRequiredService<IOptions<GameOptions>>().Value.Restart.HereSeconds = 1; // the standard one, shorter than the death's

        var (again, _) = await server.EnterGameAsync("longe", "Longe", ct);
        await using var _ = again;
        var back = (PlayerEntity)server.Player("Longe");
        await Task.Delay(TimeSpan.FromSeconds(2), ct);

        (await server.ReadAsync(() => back.Dead)).Should().BeTrue();
    }

    private static async Task<TestServer> StartAsync(int hereSeconds)
    {
        var server = new TestServer
        {
            GameSettings = o => (o.Death.OneIn, o.Death.MinLevel, o.Death.SharePercent, o.Restart.HereSeconds) = (1, 1, 3, hereSeconds),
        };
        await server.InitializeAsync();
        return server;
    }

    /// <summary>A monster kills him away from the town, and he closes the game. Where he fell and what 3 % of his level is</summary>
    private static async Task<((int, int) At, uint Loss)> DieAndLeaveAsync(TestServer server, string account, string name, CancellationToken ct)
    {
        var (bot, _) = await server.EnterGameAsync(account, name, ct);
        var player = (PlayerEntity)server.Player(name);
        await server.OnTheTickAsync(() => player.Move(player.PositionX + 3000, player.PositionY + 2000));
        var dog = server.SpawnMonster(TestServer.WildDog, player.PositionX + 100, player.PositionY);
        await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == dog.Vid, HeadlessClient.DefaultTimeout, ct);
        var (at, loss) = ((0, 0), 0u);
        await server.OnTheTickAsync(() =>
        {
            player.Player.Level = 4; // the seed table has five levels
            player.Player.Experience = Experience;
            loss = (uint)((long)player.GetPoint(EPoint.NEEDED_EXPERIENCE) * 3 / 100);
            player.Damage(dog, EDamageType.NORMAL, 1_000_000);
            at = (player.PositionX, player.PositionY);
        });
        loss.Should().BeGreaterThan(0u);
        await LeaveAsync(server, bot, name, ct);
        return (at, loss);
    }

    private static async Task LeaveAsync(TestServer server, HeadlessClient bot, string name, CancellationToken ct)
    {
        await bot.DisposeAsync();
        await TestServer.WaitUntilAsync(async () => await server.ReadAsync(() => server.World.GetPlayer(name) is null), "left", ct);
    }
}
