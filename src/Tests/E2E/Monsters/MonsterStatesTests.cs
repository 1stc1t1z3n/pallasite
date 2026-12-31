using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API;
using Pallasite.API.Game.Types.Monsters;
using Pallasite.API.Packets;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>A berserk monster short of life hits the bot it bites harder. Its own server: the dog's data changes</summary>
public sealed class MonsterStatesTests(TestServer server) : IClassFixture<TestServer>
{
    [Fact]
    public async Task ABerserkDogShortOfLife_BitesHarderAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var dog = server.Services.GetRequiredService<IMonsterManager>().GetMonster(TestServer.WildDog)!;
        (dog.Hp, dog.DamageMultiply, dog.AiFlag, dog.BerserkPoint) = (10_000, 1, EAiFlags.BERSERK, 50);
        (dog.DamageRange[0], dog.DamageRange[1]) = (500, 500);
        Array.Clear(dog.Enchantments);
        dog.DrainSp = 0;
        var (bot, _) = await server.EnterGameAsync("furioso", "Furioso", ct);
        await using var _b = bot;
        var player = server.Player("Furioso");
        var mob = server.SpawnMonster(TestServer.WildDog, player.PositionX + 100, player.PositionY);
        await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == mob.Vid, HeadlessClient.DefaultTimeout, ct);
        await server.OnTheTickAsync(() =>
        {
            player.Health = 1_000_000;
            mob.Target = player;
        });

        var calm = (await bot.WaitForAsync<DamageInfo>(d => d.Vid == player.Vid && d.Damage > 0, HeadlessClient.DefaultTimeout, ct)).Damage;
        await server.OnTheTickAsync(() => mob.Health = 4_000);
        var raging = await bot.WaitForAsync<DamageInfo>(d => d.Vid == player.Vid && d.Damage > calm, HeadlessClient.DefaultTimeout, ct);

        raging.Damage.Should().BeGreaterThan(calm * 3 / 2);
        await server.OnTheTickAsync(() => mob.Target = null);
    }
}
