using AwesomeAssertions;
using Pallasite.API.Game.Types.Combat;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Players;
using Pallasite.API.Game.Types.Skills;
using Pallasite.API.Packets;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>Berserk, Fear and Blessing cast the way the client asks, then hit (docs/design/combat/berserk-fear.md)</summary>
public sealed class StanceSkillTests(TestServer server) : IClassFixture<TestServer>
{
    private const int Life = 1_000_000;

    private async Task<(HeadlessClient Bot, PlayerEntity Player, MonsterEntity Dog)> CasterAsync(string name, EPlayerClassGendered race,
        ESkill skill, ESkillLevel level, CancellationToken ct)
    {
        var (bot, _) = await server.EnterGameAsync(name.ToLowerInvariant(), name, ct, race);
        var player = (PlayerEntity)server.Player(name);
        await server.OnTheTickAsync(() =>
        {
            player.SetPoint(EPoint.LEVEL, 30);
            player.Skills.SetSkillGroup(ESkillGroup.BRANCH_A);
            player.Skills.SetLevel(skill, level);
        });
        var dog = (MonsterEntity)server.SpawnMonster(TestServer.WildDog, player.PositionX + 5_000, player.PositionY);
        return (bot, player, dog);
    }

    private async Task CastAsync(HeadlessClient bot, PlayerEntity player, ESkill skill, CancellationToken ct)
    {
        await bot.SendAsync(new PlayerUseSkill { SkillId = (int)skill, TargetVid = 0 }, ct);
        await bot.SyncAsync(ct);
        await server.OnTheTickAsync(() => player.HasAffect((uint)skill).Should().BeTrue());
    }

    // what each of so many hits of 100 took from the player
    private async Task<List<long>> HitsAsync(PlayerEntity player, MonsterEntity dog, int count, EDamageType type = EDamageType.NORMAL)
    {
        List<long> taken = [];
        await server.OnTheTickAsync(() =>
        {
            for (var i = 0; i < count; i++)
            {
                player.Health = Life;
                player.Damage(dog, type, 100);
                taken.Add(Life - player.Health);
            }
        });
        return taken;
    }

    [Fact]
    public async Task Berserk_ItsUserTakesMoreFromPlainHitsAndArrowsAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (bot, player, dog) = await CasterAsync("Furia", EPlayerClassGendered.WARRIOR_MALE, ESkill.BERSERKER_FURY, ESkillLevel.GRAND_MASTER_G1, ct);
        await using var _ = bot;
        (await HitsAsync(player, dog, 1)).Should().Equal(100);

        await CastAsync(bot, player, ESkill.BERSERKER_FURY, ct);

        (await HitsAsync(player, dog, 1)).Should().Equal(120);
        (await HitsAsync(player, dog, 1, EDamageType.NORMAL_RANGE)).Should().Equal(120);
        (await HitsAsync(player, dog, 1, EDamageType.MELEE)).Should().Equal(100);
        (await HitsAsync(player, dog, 1, EDamageType.MAGIC)).Should().Equal(100);
        (await HitsAsync(player, dog, 1, EDamageType.POISON)).Should().Equal(100);
    }

    [Fact]
    public async Task Fear_ArrowsMissItsHolder_AndPlainHitsDoLessAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (bot, player, dog) = await CasterAsync("Medo", EPlayerClassGendered.SURA_MALE, ESkill.FEAR, ESkillLevel.PERFECT_MASTER_P, ct);
        await using var _ = bot;
        (await HitsAsync(player, dog, 20)).Should().AllBeEquivalentTo(100L);

        await CastAsync(bot, player, ESkill.FEAR, ct);

        (await HitsAsync(player, dog, 100)).Should().AllBeEquivalentTo(63L, "a blow from near does not miss");
        (await HitsAsync(player, dog, 200, EDamageType.NORMAL_RANGE)).Distinct().Should().BeEquivalentTo([0L, 63L], "37 % of the arrows miss");
        (await HitsAsync(player, dog, 20, EDamageType.MELEE)).Should().AllBeEquivalentTo(100L, "skills are not touched");

        dog.Bolting = true; // a monster's magic shot
        var bolts = await HitsAsync(player, dog, 50, EDamageType.MAGIC);
        dog.Bolting = false;
        bolts.Should().AllBeEquivalentTo(100L);
    }

    [Fact]
    public async Task Blessing_TakesFromAPlainHitOnceAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (bot, player, dog) = await CasterAsync("Graca", EPlayerClassGendered.SHAMAN_MALE, ESkill.BLESSING, ESkillLevel.NORMAL17, ct);
        await using var _ = bot;

        await CastAsync(bot, player, ESkill.BLESSING, ct);

        (await HitsAsync(player, dog, 1)).Should().Equal(88);
    }
}
