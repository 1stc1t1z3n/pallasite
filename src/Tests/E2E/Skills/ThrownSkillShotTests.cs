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
/// The sura's and the shaman's thrown skills, in the client's own order of packets: FlyTargeting names the target, PlayerUseSkill uses the skill, Shoot fires it with the
/// skill's number. The name must be taken for them as for the archer, or the shot hits nobody
/// </summary>
public sealed class ThrownSkillShotTests
{
    [Theory]
    [InlineData(EPlayerClassGendered.SURA_MALE, ESkillGroup.BRANCH_B, ESkill.DARK_STRIKE)]
    [InlineData(EPlayerClassGendered.SHAMAN_FEMALE, ESkillGroup.BRANCH_A, ESkill.FLYING_TALISMAN)]
    public async Task AThrownSkill_NamedUsedAndShot_HurtsTheTargetAsync(EPlayerClassGendered job, ESkillGroup branch, ESkill skill)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer();
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("lancador", "Lancador", ct, job);
        await using var _ = bot;
        var player = (PlayerEntity)server.Player("Lancador");
        await server.OnTheTickAsync(() =>
        {
            player.SetPoint(EPoint.LEVEL, 30);
            player.Mana = 1000;
            player.Skills.SetSkillGroup(branch);
            player.Skills.SetLevel(skill, ESkillLevel.NORMAL17);
        });
        var dog = server.SpawnMonster(TestServer.WildDog, player.PositionX + 300, player.PositionY);
        await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == dog.Vid, HeadlessClient.DefaultTimeout, ct);
        var full = dog.Health;

        await bot.SendAsync(new FlyTargeting { TargetVid = dog.Vid, X = dog.PositionX, Y = dog.PositionY }, ct);
        await bot.SendAsync(new PlayerUseSkill { SkillId = (int)skill, TargetVid = (int)dog.Vid }, ct);
        await bot.SendAsync(new Shoot { Type = (byte)skill }, ct);
        await bot.SyncAsync(ct);

        dog.Health.Should().BeLessThan(full, $"{skill} hits what the client named");
    }
}
