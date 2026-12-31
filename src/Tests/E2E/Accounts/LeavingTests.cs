using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Packets;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>Leaving is no way to heal: who loses the connection and comes back later has what he had (docs/design/world/logout-wait.md)</summary>
public sealed class LeavingTests
{
    private const uint Potion = 94; // a skill's affect stands for a potion's

    [Fact]
    public async Task AConnectionCutInAFight_LeavesAtOnce_AndComesBackLaterWithTheSameLifeSpiritAndEffectTimesAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer { GameSettings = o => o.Logout = new() };
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("corte", "Corte", ct);
        var player = (PlayerEntity)server.Player("Corte");
        var accountId = player.Player.AccountId;
        var (life, spirit) = (0L, 0L);
        await using (bot)
        {
            var dog = server.SpawnMonster(TestServer.WildDog, player.PositionX + 100, player.PositionY);
            await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == dog.Vid, TestServer.ConditionTimeout, ct);
            await bot.AttackAsync(dog.Vid, ct);
            await bot.SyncAsync(ct);
            await server.OnTheTickAsync(() =>
            {
                player.AddAffect(Potion, EApplyType.ATTACK_SPEED, 10, 0, 20, 0);
                player.StartStun(TimeSpan.FromSeconds(20));
                player.StartSlow(TimeSpan.FromSeconds(20), 30);
                (player.Health, player.Mana) = (100, 7);
                (life, spirit) = (player.Health, player.Mana);
            });
        }

        // no count of the fight's ten seconds for a cut: gone as soon as the server sees it
        var cut = System.Diagnostics.Stopwatch.StartNew();
        await TestServer.WaitUntilAsync(async () =>
            server.World.GetPlayer("Corte") is null && await server.Services.GetRequiredService<ICacheManager>()
                .Shared.ExistsAsync($"account:token:{accountId}") == 0, "Corte left and was saved", ct);
        cut.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(9));
        await Task.Delay(TimeSpan.FromSeconds(5), ct);

        var (again, _) = await server.EnterGameAsync("corte", "Corte", ct);
        await using var _again = again;
        var back = (PlayerEntity)server.Player("Corte");
        await server.OnTheTickAsync(() =>
        {
            (back.Health, back.Mana).Should().Be((life, spirit));
            back.IsDisabled.Should().BeTrue("still stunned");
            var left = back.AffectsToSave().ToDictionary(a => a.Type, a => a.Duration);
            // 20 s when he left, 5 s and the relog away: it stood still
            left[Potion].Should().BeInRange(17, 20);
            left[PlayerEntity.StunAffect].Should().BeInRange(17, 20);
            left[211].Should().BeInRange(17, 20, "the slow");
        });
    }
}
