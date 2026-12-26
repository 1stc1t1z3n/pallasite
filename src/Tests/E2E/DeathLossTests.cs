using AwesomeAssertions;
using Pallasite.API.Game.Types.Combat;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Packets;
using Pallasite.Game;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>A monster kills a character, who restarts on the spot: he loses experience, and the client is told the new number and why</summary>
public sealed class DeathLossTests
{
    [Fact]
    public async Task BelowTheLevelThatLoses_TheDeathIsNotToldToCostAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer();
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("semcusto", "Semcusto", ct);
        await using var _b = bot;
        var player = server.Player("Semcusto");
        var dog = server.SpawnMonster(TestServer.WildDog, player.PositionX + 100, player.PositionY);
        await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == dog.Vid, HeadlessClient.DefaultTimeout, ct);
        await server.OnTheTickAsync(() => player.Damage(dog, EDamageType.NORMAL, 1_000_000)); // level 1: below Game:Death:MinLevel

        await bot.WaitForAsync<CharacterDead>(d => d.Vid == player.Vid, HeadlessClient.DefaultTimeout, ct);
        await bot.SyncAsync(ct);

        bot.PacketLog.Count(e => !e.Sent && e.Packet is ChatOutcoming c && c.Message == Texts.Combat.DeathMayCost.Format(player.Language)).Should().Be(0);
    }

    [Fact]
    public async Task AMonsterKills_TheRestartOnTheSpotTakesExperience_AndTheClientIsToldAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer { GameSettings = o => (o.Death.OneIn, o.Death.MinLevel, o.Death.SharePercent, o.Restart.HereSeconds) = (1, 1, 3, 0) }; // a flat 3 % at level 4, below the classic bands
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("cai", "Cai", ct);
        await using var _b = bot;
        var player = server.Player("Cai");
        var dog = server.SpawnMonster(TestServer.WildDog, player.PositionX + 100, player.PositionY);
        await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == dog.Vid, HeadlessClient.DefaultTimeout, ct);
        uint needed = 0;
        await server.OnTheTickAsync(() =>
        {
            player.Player.Level = 4; // the seed table has five levels
            player.Player.Experience = 1_000;
            needed = player.GetPoint(EPoint.NEEDED_EXPERIENCE);
            player.Damage(dog, EDamageType.NORMAL, 1_000_000);
        });
        var dead = false;
        await server.OnTheTickAsync(() => dead = player.Dead);
        dead.Should().BeTrue();

        await bot.ChatAsync("/restart_here", ct);

        await TestServer.WaitUntilAsync(async () =>
        {
            var up = false;
            await server.OnTheTickAsync(() => up = !player.Dead);
            return up;
        }, "up again", ct);
        var lost = (uint)((long)needed * 3 / 100);
        needed.Should().BeGreaterThan(0u);
        await bot.WaitForAsync<ChatOutcoming>(c => c.Message == Texts.Combat.DeathMayCost.Format(player.Language), HeadlessClient.DefaultTimeout, ct); // told at the death: it can cost
        await bot.WaitForAsync<CharacterPointChange>(p => p.Type == (byte)EPoint.EXPERIENCE && p.Amount == -(int)lost,
            HeadlessClient.DefaultTimeout, ct);
        await bot.WaitForAsync<ChatOutcoming>(c => c.Message.Contains("lost", StringComparison.Ordinal) || c.Message.Contains("Perdeste", StringComparison.Ordinal),
            HeadlessClient.DefaultTimeout, ct);
        var now = 0u;
        await server.OnTheTickAsync(() => now = player.GetPoint(EPoint.EXPERIENCE));
        now.Should().Be(1_000 - lost);
    }
}
