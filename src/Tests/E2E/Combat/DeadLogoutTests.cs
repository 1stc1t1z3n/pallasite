using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Pallasite.API;
using Pallasite.Auth.Persistence;
using Pallasite.API.Game.Types.Combat;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Players;
using Pallasite.API.Core.Timekeeping;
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

    private readonly Clock _clock = new();

    /// <summary>The game reads the test's clock; the tick keeps the machine's, or a stopped clock would stop the ticks</summary>
    private void UseClock(IServiceCollection services) =>
        services.AddSingleton<TimeProvider>(_clock).AddSingleton(new ServerClock(TimeProvider.System));

    /// <summary>
    /// The server's time: the machine's until <see cref="Stop"/>, then it moves only by <see cref="Advance"/>, so no slow login ends a death's wait
    /// </summary>
    private sealed class Clock : TimeProvider
    {
        private (long Stamp, DateTimeOffset Utc)? _stopped;
        private TimeSpan _ahead;
        private readonly Lock _lock = new();

        public void Stop()
        {
            lock (_lock) _stopped ??= (base.GetTimestamp(), base.GetUtcNow());
        }

        public void Advance(TimeSpan by)
        {
            lock (_lock) _ahead += by;
        }

        public override long GetTimestamp()
        {
            lock (_lock) return (_stopped?.Stamp ?? base.GetTimestamp()) + (long)(_ahead.TotalSeconds * TimestampFrequency);
        }

        public override DateTimeOffset GetUtcNow()
        {
            lock (_lock) return (_stopped?.Utc ?? base.GetUtcNow()) + _ahead;
        }
    }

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

        _clock.Advance(TimeSpan.FromSeconds(8));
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
        _clock.Advance(TimeSpan.FromSeconds(2.2));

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
        _clock.Advance(TimeSpan.FromSeconds(2));
        await Task.Delay(TimeSpan.FromMilliseconds(500), ct); // some ticks with the standard wait over

        (await server.ReadAsync(() => back.Dead)).Should().BeTrue();
    }

    /// <summary>The map he fell on is closed at the next login: he is sent home, and the rest of the wait is served there</summary>
    [Fact]
    public async Task TheMapClosedMeanwhile_HeIsSentHome_AndStillHeldAsync()
    {
        const string Other = "metin2_map_other";
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer { MoreMaps = [$"{Other} 0 0 4 4"], GameSettings = o => o.Restart.HereSeconds = 30, ReplaceServices = UseClock };
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("fechado", "Fechado", ct);
        await server.OnTheTickAsync(() => server.Player("Fechado").Move(500, 600));
        await server.FollowWarpAsync("fechado", bot, "Fechado", ct);
        _clock.Stop();
        await server.OnTheTickAsync(() => server.Player("Fechado").Die());
        await LeaveAsync(server, bot, "Fechado", ct);
        server.Services.GetRequiredService<IOptions<GameOptions>>().Value.Maps.Closed = [Other];

        var (again, _) = await server.EnterGameAsync("fechado", "Fechado", ct);
        await using var _ = again;
        var back = (PlayerEntity)server.Player("Fechado");

        await server.OnTheTickAsync(() =>
        {
            back.Map!.Name.Should().Be(TestServer.MapName);
            back.Dead.Should().BeTrue();
        });
    }

    /// <summary>A login dropped after the character was loaded and before it entered the game keeps the wait for the next one</summary>
    [Fact]
    public async Task ALoginDroppedBeforeTheEntry_KeepsTheWaitAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync(hereSeconds: 30);
        await DieAndLeaveAsync(server, "cortado", "Cortado", ct);
        var account = Guid.Empty;
        await using (var dropped = await HeadlessClient.ConnectAsync(server.Auth, server.Game, "cortado", TestServer.Password, cancellationToken: ct))
        {
            await dropped.CreateOrSelectCharacterAsync("Cortado", EPlayerClassGendered.SURA_MALE, ct); // loaded, never entered
            using var scope = server.Services.CreateScope();
            account = (await scope.ServiceProvider.GetRequiredService<IAccountManager>().FindByNameAsync("cortado"))!.Id;
        }

        await TestServer.WaitUntilAsync(async () => await server.Services.GetRequiredService<ICacheManager>().Shared.ExistsAsync($"account:token:{account}") == 0,
            "the dropped session ended", ct);

        var (again, _) = await server.EnterGameAsync("cortado", "Cortado", ct);
        await using var _ = again;
        var back = (PlayerEntity)server.Player("Cortado");

        (await server.ReadAsync(() => back.Dead)).Should().BeTrue();
    }

    /// <summary>A server that stops while he lies dead logs him out as any logout: the loss once, the place and the wait kept</summary>
    [Fact]
    public async Task AServerStopWhileHeLiesDead_KeepsTheLossThePlaceAndTheWaitAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync(hereSeconds: 60);
        var fell = await DieAndLeaveAsync(server, "parado", "Parado", ct, leave: false);

        await server.RestartAsync();

        var (again, _) = await server.EnterGameAsync("parado", "Parado", ct);
        await using var _ = again;
        var back = (PlayerEntity)server.Player("Parado");
        await server.OnTheTickAsync(() =>
        {
            back.Dead.Should().BeTrue();
            (back.PositionX, back.PositionY).Should().Be(fell.At);
            back.GetPoint(EPoint.EXPERIENCE).Should().Be(Experience - fell.Loss);
        });
    }

    private async Task<TestServer> StartAsync(int hereSeconds)
    {
        var server = new TestServer
        {
            ReplaceServices = UseClock,
            GameSettings = o => (o.Death.OneIn, o.Death.MinLevel, o.Death.SharePercent, o.Restart.HereSeconds) = (1, 1, 3, hereSeconds),
        };
        await server.InitializeAsync();
        return server;
    }

    /// <summary>A monster kills him away from the town, and he closes the game. Where he fell and what 3 % of his level is</summary>
    private async Task<((int, int) At, uint Loss)> DieAndLeaveAsync(TestServer server, string account, string name, CancellationToken ct, bool leave = true)
    {
        var (bot, _) = await server.EnterGameAsync(account, name, ct);
        var player = (PlayerEntity)server.Player(name);
        await server.OnTheTickAsync(() => player.Move(player.PositionX + 3000, player.PositionY + 2000));
        var dog = server.SpawnMonster(TestServer.WildDog, player.PositionX + 100, player.PositionY);
        await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == dog.Vid, HeadlessClient.DefaultTimeout, ct);
        var (at, loss) = ((0, 0), 0u);
        _clock.Stop();
        await server.OnTheTickAsync(() =>
        {
            player.Player.Level = 4; // the seed table has five levels
            player.Player.Experience = Experience;
            loss = (uint)((long)player.GetPoint(EPoint.NEEDED_EXPERIENCE) * 3 / 100);
            player.Damage(dog, EDamageType.NORMAL, 1_000_000);
            at = (player.PositionX, player.PositionY);
        });
        loss.Should().BeGreaterThan(0u);
        if (leave) await LeaveAsync(server, bot, name, ct);
        return (at, loss);
    }

    private static async Task LeaveAsync(TestServer server, HeadlessClient bot, string name, CancellationToken ct)
    {
        await bot.DisposeAsync();
        await TestServer.WaitUntilAsync(async () => await server.ReadAsync(() => server.World.GetPlayer(name) is null), "left", ct);
    }
}
