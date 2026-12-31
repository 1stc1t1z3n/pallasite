using AwesomeAssertions;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Packets;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>BAL-05 (second half): two players who are not in a party share a kill by the damage each did (docs/design/combat/damage-split.md)</summary>
public sealed class DamageSplitTests
{
    [Fact]
    public async Task TwoPlayersOutsideAParty_ShareTheKillByDamage_AndTheLastHitterDoesNotTakeItAll()
    {
        var ct = TestContext.Current.CancellationToken;
        var timeout = HeadlessClient.DefaultTimeout;
        await using var server = new TestServer();
        await server.InitializeAsync();
        var (first, _) = await server.EnterGameAsync("danoa", "DanoA", ct);
        var (second, _) = await server.EnterGameAsync("danob", "DanoB", ct);
        await using var _1 = first;
        await using var _2 = second;
        var a = server.Player("DanoA");
        var b = server.Player("DanoB");
        var dog = server.SpawnMonster(TestServer.WildDog, a.PositionX + 100, a.PositionY);
        await first.WaitForAsync<SpawnCharacter>(s => s.Vid == dog.Vid, timeout, ct);
        await second.WaitForAsync<SpawnCharacter>(s => s.Vid == dog.Vid, timeout, ct);

        var hit = (await first.AttackAsync(dog.Vid, ct)).Damage; // A hurts it once, B finishes it
        hit.Should().BePositive();
        await TestServer.KillAsync(second, b, dog, ct, hit);

        // the dog gives 15: 3 (a fifth) to whoever did more damage, the other 12 by the damage each did, the overkill counting for nothing
        var hp = (int)dog.Proto.Hp;
        await TestServer.WaitForExperienceAsync(second, timeout, ct);
        await first.SyncAsync(ct);
        var (aDamage, bDamage) = (hit, hp - hit);
        a.GetPoint(EPoint.EXPERIENCE).Should().Be((uint)(12 * aDamage / hp + (aDamage >= bDamage ? 3 : 0)));
        b.GetPoint(EPoint.EXPERIENCE).Should().Be((uint)(12 * bDamage / hp + (bDamage > aDamage ? 3 : 0)));
        (a.GetPoint(EPoint.EXPERIENCE) + b.GetPoint(EPoint.EXPERIENCE)).Should().BeLessThanOrEqualTo(15);
    }
}
