using AwesomeAssertions;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Packets;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>
/// Monster regeneration (docs/design/monster-regeneration.md): a player hurts a monster and leaves; out of combat the monster recovers by its data;
/// the player who comes later and kills it takes all of the experience, not the share of the damage the first one did
/// </summary>
public sealed class MonsterRegenTests
{
    [Fact]
    public async Task AMonsterLeftAlone_RecoversAndForgetsWhoHurtIt_SoTheNextKillerTakesAll()
    {
        var ct = TestContext.Current.CancellationToken;
        var timeout = HeadlessClient.DefaultTimeout;
        await using var server = new TestServer
        {
            Configuration = new Dictionary<string, string?>
            {
                ["Game:Battle:MonsterRegen"] = "true", ["Game:Battle:MonsterRegenIdleSeconds"] = "1",
            }
        };
        await server.InitializeAsync();
        var (first, _) = await server.EnterGameAsync("regena", "RegenA", ct);
        var a = server.Player("RegenA");
        var dog = server.SpawnMonster(TestServer.WildDog, a.PositionX + 100, a.PositionY);
        dog.Proto.RegenDelay = 1; // the seed's dog, quick for the test: all of its life back in a second
        dog.Proto.RegenPercentage = 100;
        await first.WaitForAsync<SpawnCharacter>(s => s.Vid == dog.Vid, timeout, ct);

        (await first.AttackAsync(dog.Vid, ct)).Damage.Should().BePositive();
        dog.Health.Should().BeLessThan(dog.Proto.Hp);
        await first.DisposeAsync(); // leaves the fight: nobody hits the dog, the dog hits nobody

        var until = DateTime.UtcNow.AddSeconds(30);
        while (dog.Health < dog.Proto.Hp && DateTime.UtcNow < until) await Task.Delay(200, ct);
        dog.Health.Should().Be(dog.Proto.Hp, "out of combat it recovered by its data");

        var (second, _) = await server.EnterGameAsync("regenb", "RegenB", ct);
        await using var _2 = second;
        var b = server.Player("RegenB");
        await second.WaitForAsync<SpawnCharacter>(s => s.Vid == dog.Vid, timeout, ct);
        await TestServer.KillAsync(second, b, dog, ct);

        await second.WaitForAsync<CharacterPoints>(p => p.Points[(int)EPoint.EXPERIENCE] > 0, timeout, ct);
        b.GetPoint(EPoint.EXPERIENCE).Should().Be(15, "the whole of the dog's 15: the first player's hit was forgotten when it was whole");
    }
}
