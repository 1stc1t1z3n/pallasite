using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Combat;
using Pallasite.API.Game.Types.Players;
using Pallasite.API.Game.Types.Skills;
using Pallasite.API.Packets;
using Pallasite.Game;
using Pallasite.Game.Extensions;
using Pallasite.Game.Skills;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>
/// The skill of a boss (docs/design/monsters/monster-skills.md), with made-up numbers: two bots fight the dog turned into a boss with a crush of 300 around it; both see its
/// motion (MOB_SKILL, slot 0) and then both are hit by the blow
/// </summary>
public sealed class MonsterSkillTests
{
    [Fact]
    public async Task TheBossCasts_BothFightersSeeTheMotionAndTakeTheBlow_TheOneFarAwayDoesNotAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var timeout = HeadlessClient.DefaultTimeout;
        await using var server = new TestServer();
        await server.InitializeAsync();
        var (first, _) = await server.EnterGameAsync("bossa", "BossA", ct);
        var (second, _) = await server.EnterGameAsync("bossb", "BossB", ct);
        await using var _1 = first;
        await using var _2 = second;
        var a = server.Player("BossA");
        var dog = server.SpawnMonster(TestServer.WildDog, a.PositionX + 100, a.PositionY);
        dog.Health = 1_000_000;
        var skill = new SkillData
        {
            Id = ESkill.UNKNOWN, Number = 900, Name = "Crush", MaxLevel = 1, PointPoly = "-5*k*atk", CooldownPoly = "4", SplashRange = 300,
            SkillType = ESkillType.MELEE, Flags = ESkillFlags.ATTACK | ESkillFlags.SPLASH | ESkillFlags.USE_MELEE_DAMAGE,
        };
        dog.Skills = new MonsterSkillCaster(dog, skill, 27, new MonsterSkillRow { ChancePercent = 100 },
            new MonsterSkillsOptions(), motionHit: null);
        await first.WaitForAsync<SpawnCharacter>(s => s.Vid == dog.Vid, timeout, ct);
        await second.WaitForAsync<SpawnCharacter>(s => s.Vid == dog.Vid, timeout, ct);

        await first.AttackAsync(dog.Vid, ct); // the dog has a target now: it fights, and casts when its first use is due
        await first.WaitForAsync<CharacterMoveOut>(m => m.Vid == dog.Vid && m.MovementType == CharacterMovementType.MOB_SKILL, timeout, ct);
        await second.WaitForAsync<CharacterMoveOut>(m => m.Vid == dog.Vid && m.MovementType == CharacterMovementType.MOB_SKILL, timeout, ct);

        // the blow: a hit on each of them from the dog, after the warning
        await first.WaitForAsync<DamageInfo>(d => d.Vid == a.Vid && d.Damage > 0, timeout, ct);
        await second.WaitForAsync<DamageInfo>(d => d.Vid == server.Player("BossB").Vid && d.Damage > 0, timeout, ct);
    }

    [Fact]
    public async Task ThePushOfTheBlow_ThrowsTheFighterAway_AndHisNextStepFromThereIsAcceptedAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var timeout = HeadlessClient.DefaultTimeout;
        await using var server = new TestServer();
        await server.InitializeAsync();
        var (first, _) = await server.EnterGameAsync("pusha", "PushA", ct);
        var (second, _) = await server.EnterGameAsync("pushb", "PushB", ct);
        await using var _1 = first;
        await using var _2 = second;
        var a = server.Player("PushA");
        var dog = server.SpawnMonster(TestServer.WildDog, a.PositionX + 100, a.PositionY);
        dog.Health = 1_000_000;
        var skill = new SkillData
        {
            Id = ESkill.UNKNOWN, Number = 900, Name = "Crush", MaxLevel = 1, PointPoly = "-5*k*atk", CooldownPoly = "4", SplashRange = 300,
            SkillType = ESkillType.MELEE, Flags = ESkillFlags.ATTACK | ESkillFlags.SPLASH | ESkillFlags.USE_MELEE_DAMAGE,
        };
        dog.Skills = new MonsterSkillCaster(dog, skill, 27, new MonsterSkillRow { ChancePercent = 100, PushUnits = 200 },
            new MonsterSkillsOptions(), motionHit: null);
        await first.WaitForAsync<SpawnCharacter>(s => s.Vid == dog.Vid, timeout, ct);
        await second.WaitForAsync<SpawnCharacter>(s => s.Vid == dog.Vid, timeout, ct);
        var before = a.PositionX;

        await first.AttackAsync(dog.Vid, ct);
        var thrown = await first.WaitForAsync<SyncPositionOut>(p => BitConverter.ToUInt32(p.Data, 0) == a.Vid, timeout, ct);
        var x = BitConverter.ToInt32(thrown.Data, 4);
        var y = BitConverter.ToInt32(thrown.Data, 8);
        x.Should().BeLessThan(before, "away from the dog, which stood on his right");
        await second.WaitForAsync<SyncPositionOut>(p => BitConverter.ToUInt32(p.Data, 0) == a.Vid, timeout, ct);

        // his client goes on from the place he was thrown to: a step of a walk from there is accepted and shown to the other
        await first.SendAsync(new CharacterMove { MovementType = CharacterMovementType.MOVE, PositionX = x - 40, PositionY = y }, ct);
        await second.WaitForAsync<CharacterMoveOut>(m => m.Vid == a.Vid && m.MovementType == CharacterMovementType.MOVE && m.PositionX == x - 40, timeout, ct);
    }

    /// <summary>As the server builds it from a row and the slots of the table; the skill has no row in the data, so it takes the stand-in</summary>
    [Fact]
    public async Task AMonsterWithARow_UsesItsSkill_AtThePointAheadOfItAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var timeout = HeadlessClient.DefaultTimeout;
        await using var server = new TestServer
        {
            GameSettings = o => o.MonsterSkills.Monsters[TestServer.WildDog] = new MonsterSkillRow
            {
                ChancePercent = 100, Hits = [new() { DelaySeconds = 0.5, Distance = 100, Radius = 300 }],
            },
        };
        await server.InitializeAsync();
        var boss = server.Services.GetRequiredService<IMonsterManager>().GetMonster(TestServer.WildDog)!;
        boss.Hp = 1_000_000;
        typeof(MonsterData).GetProperty(nameof(MonsterData.Skills))!.SetValue(boss, new[] { new MonsterSkillData { Id = 260, Level = 10 } }); // init-only
        var (bot, _) = await server.EnterGameAsync("chefe", "Chefe", ct);
        await using var _b = bot;
        var player = server.Player("Chefe");
        var mob = server.SpawnMonster(TestServer.WildDog, player.PositionX + 100, player.PositionY);
        await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == mob.Vid, timeout, ct);

        await server.OnTheTickAsync(() => mob.Target = player);

        await bot.WaitForAsync<CharacterMoveOut>(m => m.Vid == mob.Vid && m.MovementType == CharacterMovementType.MOB_SKILL, timeout, ct);
        await bot.WaitForAsync<DamageInfo>(d => d.Vid == player.Vid && d.Damage > 0, timeout, ct);
    }
}
