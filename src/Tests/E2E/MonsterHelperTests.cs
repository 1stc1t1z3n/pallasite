using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Packets;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>A monster with a summon number, seen by the bot that fights it (docs/design/monsters/monster-helpers.md). Its own server: the dog's data changes</summary>
public sealed class MonsterHelperTests(TestServer server) : IClassFixture<TestServer>
{
    [Fact]
    public async Task TheBotFightsTheDog_SeesAHelperCome_AndGoWhenTheDogDiesAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var wait = TimeSpan.FromSeconds(90); // a quarter chance at each second
        var dog = server.Services.GetRequiredService<IMonsterManager>().GetMonster(TestServer.WildDog)!;
        typeof(MonsterData).GetProperty(nameof(MonsterData.SummonId))!.SetValue(dog, TestServer.WildDog);
        dog.Hp = 100_000;
        var (bot, _) = await server.EnterGameAsync("chama", "Chama", ct);
        await using var _b = bot;
        var player = server.Player("Chama");
        await server.OnTheTickAsync(() => player.Health = 1_000_000);
        var caller = server.SpawnMonster(TestServer.WildDog, player.PositionX + 100, player.PositionY);
        await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == caller.Vid, HeadlessClient.DefaultTimeout, ct);

        await bot.AttackAsync(caller.Vid, ct);
        var helper = await bot.WaitForAsync<SpawnCharacter>(s => s.Class == TestServer.WildDog && s.Vid != caller.Vid, wait, ct);

        await server.OnTheTickAsync(() => caller.Health = 1);
        await bot.AttackAsync(caller.Vid, ct);
        await bot.WaitForAsync<RemoveCharacter>(r => r.Vid == helper.Vid, wait, ct);
        helper.Vid.Should().NotBe(caller.Vid);
    }
}
