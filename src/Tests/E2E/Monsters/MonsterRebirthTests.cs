using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Packets;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>A monster with a resurrection number, seen by the bot that kills it (docs/design/monsters/monster-rebirth.md). Its own server: the dog's data changes</summary>
public sealed class MonsterRebirthTests(TestServer server) : IClassFixture<TestServer>
{
    [Fact]
    public async Task TheBotKillsTheDog_AndSeesTheOtherStandInItsPlaceAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var timeout = HeadlessClient.DefaultTimeout;
        var dog = server.Services.GetRequiredService<IMonsterManager>().GetMonster(TestServer.WildDog)!;
        typeof(MonsterData).GetProperty(nameof(MonsterData.ResurrectionId))!.SetValue(dog, TestServer.WildDog); // it follows itself, for ever
        dog.Hp = 1;
        var (bot, _) = await server.EnterGameAsync("renasce", "Renasce", ct);
        await using var _b = bot;
        var player = server.Player("Renasce");
        var mob = server.SpawnMonster(TestServer.WildDog, player.PositionX + 100, player.PositionY);
        await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == mob.Vid, timeout, ct);

        await bot.AttackAsync(mob.Vid, ct);

        await bot.WaitForAsync<CharacterDead>(d => d.Vid == mob.Vid, timeout, ct);
        var next = await bot.WaitForAsync<SpawnCharacter>(s => s.Class == TestServer.WildDog && s.Vid != mob.Vid, timeout, ct);
        next.Vid.Should().NotBe(mob.Vid);
    }
}
