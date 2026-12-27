using Pallasite.API.Core.Models;
using Pallasite.Game.World;
using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Players;
using Pallasite.API.Game.Types.Skills;
using Pallasite.API.Packets;
using Pallasite.Game.Skills;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>One attack skill of each class does its damage on a monster, and the chain lightning leaps</summary>
public sealed class ClassSkillTests(TestServer server) : IClassFixture<TestServer>, IAsyncLifetime
{
    private readonly List<MonsterEntity> _spawned = [];

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public async ValueTask DisposeAsync() =>
        await server.OnTheTickAsync(() =>
        {
            foreach (var dog in _spawned) dog.Map?.DespawnEntity(dog);
        });

    [Theory]
    [InlineData(EPlayerClassGendered.WARRIOR_MALE, ESkill.THREE_WAY_CUT)]
    [InlineData(EPlayerClassGendered.NINJA_MALE, ESkill.FAST_ATTACK)]
    [InlineData(EPlayerClassGendered.SURA_MALE, ESkill.FINGER_STRIKE)]
    [InlineData(EPlayerClassGendered.SHAMAN_MALE, ESkill.DRAGON_ROAR)]
    public async Task AttackSkill_OfEachClass_HurtsAMonsterAsync(EPlayerClassGendered job, ESkill skill)
    {
        var ct = TestContext.Current.CancellationToken;
        var name = "Classe" + (int)job;
        var (bot, _) = await server.EnterGameAsync(name.ToLowerInvariant(), name, ct, job);
        await using var _ = bot;
        var player = (PlayerEntity)server.Player(name);
        await server.OnTheTickAsync(() =>
        {
            player.SetPoint(EPoint.LEVEL, 30);
            player.Skills.SetSkillGroup(ESkillGroup.BRANCH_A);
            player.Skills.SetLevel(skill, ESkillLevel.NORMAL17);
        });
        var dog = server.SpawnMonster(TestServer.WildDog, player.PositionX + 100, player.PositionY);
        _spawned.Add(dog);
        await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == dog.Vid, HeadlessClient.DefaultTimeout, ct);

        await bot.SendAsync(new PlayerUseSkill { SkillId = (int)skill, TargetVid = (int)dog.Vid }, ct);
        await bot.SendAsync(new Attack { Vid = dog.Vid, SkillMotion = skill }, ct);
        await bot.SyncAsync(ct);

        dog.Health.Should().BeLessThan((int)dog.Proto.Hp, "{0} did its damage", skill);
    }

    [Fact]
    public async Task AnAreaSkill_WithThingsOnTheGround_StillHitsTheMonstersAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (bot, _) = await server.EnterGameAsync("chaocheio", "ChaoCheio", ct, EPlayerClassGendered.WARRIOR_MALE);
        await using var _ = bot;
        var player = (PlayerEntity)server.Player("ChaoCheio");
        await server.OnTheTickAsync(() =>
        {
            player.SetPoint(EPoint.LEVEL, 30);
            player.Skills.SetSkillGroup(ESkillGroup.BRANCH_A);
            player.Skills.SetLevel(ESkill.SWORD_SPIN, ESkillLevel.NORMAL17);
            var map = (Map)player.Map!;
            for (var i = 0; i < 8; i++) map.Lay(new ItemInstance { ItemId = 27001, Count = 1 }, player.PositionX + 20 * i - 80, player.PositionY + 40);
        });
        var dog = server.SpawnMonster(TestServer.WildDog, player.PositionX + 100, player.PositionY);
        _spawned.Add(dog);
        await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == dog.Vid, HeadlessClient.DefaultTimeout, ct);

        await bot.SendAsync(new PlayerUseSkill { SkillId = (int)ESkill.SWORD_SPIN, TargetVid = 0 }, ct);
        await bot.SendAsync(new Attack { Vid = dog.Vid, SkillMotion = ESkill.SWORD_SPIN }, ct);
        await bot.SyncAsync(ct);

        dog.Health.Should().BeLessThan((int)dog.Proto.Hp);
    }

    [Fact]
    public async Task ChainLightning_LeapsToTheMonstersAroundTheFirst_UpToItsCountAndWeakerEachTimeAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (bot, _) = await server.EnterGameAsync("relampago", "Relampago", ct, EPlayerClassGendered.SHAMAN_MALE);
        await using var _ = bot;
        var player = (PlayerEntity)server.Player("Relampago");
        await server.OnTheTickAsync(() =>
        {
            player.SetPoint(EPoint.LEVEL, 30);
            player.Skills.SetSkillGroup(ESkillGroup.BRANCH_B);
            player.Skills.SetLevel(ESkill.LIGHTNING_CLAW, ESkillLevel.NORMAL17); // 3 leaps from level 9 to 18
        });
        var dogs = new List<MonsterEntity>();
        for (var i = 0; i < 6; i++)
        {
            var dog = server.SpawnMonster(TestServer.WildDog, player.PositionX + 200 + i * 60, player.PositionY);
            dogs.Add(dog);
            _spawned.Add(dog);
        }

        await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == dogs[5].Vid, HeadlessClient.DefaultTimeout, ct);

        await bot.SendAsync(new PlayerUseSkill { SkillId = (int)ESkill.LIGHTNING_CLAW, TargetVid = (int)dogs[0].Vid }, ct);
        await bot.SyncAsync(ct);
        await server.OnTheTickAsync(() => ((PlayerSkills)player.Skills).HitWithSkill(ESkill.LIGHTNING_CLAW, dogs[0], true));

        // the leaps come 200 ms apart
        await TestServer.WaitUntilAsync(() => Task.FromResult(dogs.Count(d => d.Health < (int)d.Proto.Hp) == 4),
            "the main victim and three leaps", ct);
        await Task.Delay(1000, ct);
        dogs.Count(d => d.Health < (int)d.Proto.Hp).Should().Be(4, "three leaps at skill level 17, and no more");
        dogs[0].Health.Should().BeLessThan(dogs.Where(d => d != dogs[0]).Min(d => d.Health) + 1, "the first hit is the strongest");
    }

    [Fact]
    public async Task ChainLightning_UsedAgain_EndsTheLeapsOfTheUseBeforeAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (bot, _) = await server.EnterGameAsync("relampagob", "RelampagoB", ct, EPlayerClassGendered.SHAMAN_MALE);
        await using var _ = bot;
        var player = (PlayerEntity)server.Player("RelampagoB");
        var dogs = new List<MonsterEntity>();
        for (var i = 0; i < 6; i++)
        {
            var dog = server.SpawnMonster(TestServer.WildDog, player.PositionX + 200 + i * 60, player.PositionY);
            dogs.Add(dog);
            _spawned.Add(dog);
        }

        await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == dogs[5].Vid, HeadlessClient.DefaultTimeout, ct);
        await server.OnTheTickAsync(() =>
        {
            player.SetPoint(EPoint.LEVEL, 30);
            player.Skills.SetSkillGroup(ESkillGroup.BRANCH_B);
            player.Skills.SetLevel(ESkill.LIGHTNING_CLAW, ESkillLevel.NORMAL17);
            var skills = (PlayerSkills)player.Skills;
            var claw = server.Services.GetRequiredService<ISkillManager>().GetSkill(ESkill.LIGHTNING_CLAW)!;
            skills.OpenCast(ESkill.LIGHTNING_CLAW, claw, (int)ESkillLevel.NORMAL17, false, 0, dogs[0].Vid);
            skills.HitWithSkill(ESkill.LIGHTNING_CLAW, dogs[0], true); // its first leap is on its way
            skills.OpenCast(ESkill.LIGHTNING_CLAW, claw, (int)ESkillLevel.NORMAL17, false, 0, dogs[0].Vid); // used again, and nobody is hit yet
        });

        await Task.Delay(1000, ct);
        dogs.Count(d => d.Health < (int)d.Proto.Hp).Should().Be(1, "the leap belonged to the use before");
    }
}
