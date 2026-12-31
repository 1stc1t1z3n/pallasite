using AwesomeAssertions;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Players;
using Pallasite.API.Game.Types.Skills;
using Pallasite.API.Packets;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>
/// The sixth skill of the four warrior and ninja paths: learnt with a point as the other five, cast and paid once, its hit on a monster, the wait, and the
/// level kept over a relog. The rows are the test's own (the realm's numbers come from its skill table)
/// </summary>
public sealed class SixthSkillTests
{
    private const int Cost = 20;

    private static string Row(ESkill skill, int type, string flags) =>
        $"{(int)skill}\t{skill}\t{type}\t1\t1\t0\tHP\t-30\t{Cost}\t0\t0\t60\t-30\t0\t{flags}\t\tNONE\t0\t0\t\t0\t0\tMELEE\t5\t1\t800\t0";

    [Theory]
    [InlineData(EPlayerClassGendered.WARRIOR_MALE, ESkillGroup.BRANCH_A, ESkill.LIFE, 1, "ATTACK,USE_MELEE_DAMAGE")]
    [InlineData(EPlayerClassGendered.WARRIOR_MALE, ESkillGroup.BRANCH_B, ESkill.SWORD_ORB, 1, "ATTACK,USE_MELEE_DAMAGE")]
    [InlineData(EPlayerClassGendered.NINJA_MALE, ESkillGroup.BRANCH_A, ESkill.INSIDIOUS_POISON, 2, "ATTACK,USE_MELEE_DAMAGE,ATTACK_POISON")]
    [InlineData(EPlayerClassGendered.NINJA_MALE, ESkillGroup.BRANCH_B, ESkill.SPARK, 2, "ATTACK,USE_ARROW_DAMAGE")]
    public async Task SixthSkill_IsLearntWithAPoint_HitsOnceAWait_AndStaysOverARelogAsync(EPlayerClassGendered job, ESkillGroup group, ESkill skill,
        int type, string flags)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer { SkillRows = [Row(skill, type, flags)] };
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("sexta", "Sexta", ct, job);
        var player = (PlayerEntity)server.Player("Sexta");
        await server.OnTheTickAsync(() =>
        {
            player.SetPoint(EPoint.LEVEL, 30);
            player.Skills.SetSkillGroup(group);
            player.SetPoint(EPoint.SKILL, 1);
            player.Skills.SkillUp(skill);
            player.Skills[skill]!.Level.Should().Be((ESkillLevel)1);
        });
        var dog = server.SpawnMonster(TestServer.WildDog, player.PositionX + 100, player.PositionY);
        await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == dog.Vid, HeadlessClient.DefaultTimeout, ct);
        long mana = 0;
        await server.OnTheTickAsync(() => mana = player.Mana);

        await bot.SendAsync(new PlayerUseSkill { SkillId = (int)skill, TargetVid = (int)dog.Vid }, ct);
        await bot.SendAsync(new Attack { Vid = dog.Vid, SkillMotion = skill }, ct);
        await bot.SyncAsync(ct);

        long health = 0;
        await server.OnTheTickAsync(() =>
        {
            health = dog.Health;
            dog.Dead.Should().BeFalse("it survives the hit, so a second one would show");
            health.Should().BeLessThan(dog.Proto.Hp);
            ((long)player.Mana).Should().Be(mana - Cost);
        });

        await bot.SendAsync(new PlayerUseSkill { SkillId = (int)skill, TargetVid = (int)dog.Vid }, ct);
        await bot.SendAsync(new Attack { Vid = dog.Vid, SkillMotion = skill }, ct);
        await bot.SyncAsync(ct);

        await server.OnTheTickAsync(() =>
        {
            ((long)player.Mana).Should().Be(mana - Cost, "still waiting: nothing is paid");
            ((long)dog.Health).Should().BeGreaterThanOrEqualTo(health, "and nothing hits"); // no poison: the row has no chance of it
        });

        await bot.DisposeAsync();
        var (again, _) = await server.EnterGameAsync("sexta", "Sexta", ct, job);
        await using var _ = again;
        var relogged = (PlayerEntity)server.Player("Sexta");
        await server.OnTheTickAsync(() => relogged.Skills[skill]!.Level.Should().Be((ESkillLevel)1));
    }
}
