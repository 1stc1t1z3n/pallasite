using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Combat;
using Pallasite.API.Packets;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>A monster of the magic battle type hurts a bot beside it from where it stands, and the client gets the bolt and the hit. Its own server: the dog's data changes</summary>
public sealed class MonsterMagicTests(TestServer server) : IClassFixture<TestServer>
{
    [Fact]
    public async Task ABotInItsRange_LosesLife_AndGetsTheBoltAndTheHitAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var dog = server.Services.GetRequiredService<IMonsterManager>().GetMonster(TestServer.WildDog)!;
        dog.Hp = 10_000;
        dog.BattleType = EBattleType.MAGIC;
        dog.AttackRange = 600;
        var (bot, _) = await server.EnterGameAsync("mago", "Mago", ct);
        await using var _b = bot;
        var player = server.Player("Mago");
        var health = player.Health;
        var mob = server.SpawnMonster(TestServer.WildDog, player.PositionX + 650, player.PositionY); // past 600, inside 115 %
        await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == mob.Vid, HeadlessClient.DefaultTimeout, ct);

        await server.OnTheTickAsync(() => mob.Target = player);
        await bot.WaitForAsync<ProjectilePacket>(p => p.Shooter == mob.Vid && p.Target == player.Vid, HeadlessClient.DefaultTimeout, ct);
        var hit = await bot.WaitForAsync<DamageInfo>(d => d.Vid == player.Vid && d.Damage > 0, HeadlessClient.DefaultTimeout, ct);
        await server.OnTheTickAsync(() => mob.Target = null);

        player.Health.Should().BeLessThan(health);
        hit.Damage.Should().BeGreaterThan(0);
    }
}
