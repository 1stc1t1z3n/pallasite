using AwesomeAssertions;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Players;
using Pallasite.API.Game.Types.Skills;
using Pallasite.API.Packets;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>The shaman's summoned lightning (107): which packet of the client the server takes as its hits</summary>
public sealed class SummonLightningTests(TestServer server) : IClassFixture<TestServer>
{
    /// <summary>The lightning is not a shot skill: its hits are the <c>Attack</c> packets (one per victim); the victims within its splash of the first are hit with it</summary>
    [Fact]
    public async Task TheCast_UseThenAttack_HurtsTheVictimAndTheOnesAroundItAsync()
    {
        const string how = "attack";
        var ct = TestContext.Current.CancellationToken;
        var name = "Raio";
        var (bot, _) = await server.EnterGameAsync(name.ToLowerInvariant(), name, ct, EPlayerClassGendered.SHAMAN_MALE);
        await using var _ = bot;
        var player = (PlayerEntity)server.Player(name);
        await server.OnTheTickAsync(() =>
        {
            player.SetPoint(EPoint.LEVEL, 30);
            player.Skills.SetSkillGroup(ESkillGroup.BRANCH_B);
            player.Skills.SetLevel(ESkill.SUMMON_LIGHTNING, ESkillLevel.NORMAL01);
            player.Mana = 1000;
        });
        var dog = server.SpawnMonster(TestServer.WildDog, player.PositionX + 600, player.PositionY);
        var near = server.SpawnMonster(TestServer.WildDog, player.PositionX + 800, player.PositionY);
        try
        {
            await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == near.Vid, HeadlessClient.DefaultTimeout, ct);
            var before = dog.Health;
            var beforeNear = near.Health;
            await bot.SendAsync(new PlayerUseSkill { SkillId = (int)ESkill.SUMMON_LIGHTNING, TargetVid = (int)dog.Vid }, ct);
            await bot.SendAsync(new Attack { Vid = dog.Vid, SkillMotion = ESkill.SUMMON_LIGHTNING }, ct);

            await bot.SyncAsync(ct);
            dog.Health.Should().BeLessThan(before, "the cast with {0} did its damage", how);
            near.Health.Should().BeLessThan(beforeNear, "the splash reaches the one next to it");
        }
        finally
        {
            await server.OnTheTickAsync(() =>
            {
                dog.Map?.DespawnEntity(dog);
                near.Map?.DespawnEntity(near);
            });
        }
    }
}
