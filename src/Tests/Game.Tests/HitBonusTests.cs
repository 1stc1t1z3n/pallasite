using AwesomeAssertions;
using Pallasite.API.Game.Types.Combat;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Items;
using Pallasite.Game.World.Entities;
using Pallasite.Tests;

namespace Game.Tests;

/// <summary>
/// The item bonuses that work on a hit: life and spirit taken back as a share of the damage, mana burn, spirit when hit, life and spirit of a kill, and the plain
/// hit's own attack and defence bonuses (a skill's hit has its own)
/// </summary>
public sealed class HitBonusTests : IDisposable
{
    private readonly TickWorld _world = new(mobs: 1, players: 2, unpacedAttacks: true, firstPlayerId: 7);
    private readonly PlayerEntity _hitter, _target;
    private readonly MonsterEntity _mob;

    public HitBonusTests()
    {
        (_hitter, _target) = (_world.Players[0], _world.Players[1]);
        foreach (var p in new[] { _hitter, _target })
        {
            p.Player.MaxHp = 10000;
            p.Player.MaxSp = 5000;
            p.MaxChanged();
            p.Health = 5000;
            p.Mana = 2000;
            p.Random = FixedRandom.Highest; // 100 of 100: a chance of 100 % always fires
        }

        _world.Tick(1000); // they see each other
        var pvp = _world.Get<Pallasite.Game.PvpManager>();
        pvp.Request(_hitter, _target); // a duel: they may hit each other
        pvp.Request(_target, _hitter);
        pvp.InDuel(_hitter, _target).Should().BeTrue();
        _mob = (MonsterEntity)_world.AnyMonster;
        _mob.Stop();
        _mob.Health = 1_000_000;
    }

    public void Dispose() => _world.Dispose();

    private static void Give(PlayerEntity player, EApplyType apply, int value) => player.AddAffect(9000 + (uint)apply, apply, value, 0, 3600, 0);

    [Fact]
    public void StealHp_GivesBackThePercentOfTheDamage()
    {
        _hitter.Random = FixedRandom.Lowest; // the one hit in ten that steals
        Give(_hitter, EApplyType.STEAL_HP, 30);
        _mob.Damage(_hitter, EDamageType.NORMAL, 1000);
        _hitter.Health.Should().Be(5300);
    }

    [Fact]
    public void StealSp_GivesBackThePercentOfTheDamage()
    {
        _hitter.Random = FixedRandom.Lowest; // the one hit in ten that steals
        Give(_hitter, EApplyType.STEAL_SP, 25);
        _mob.Damage(_hitter, EDamageType.NORMAL, 1000);
        _hitter.Mana.Should().Be(2250);
    }

    [Fact]
    public void Steal_NeverTakesMoreThanTheLifeTheVictimHad()
    {
        _hitter.Random = FixedRandom.Lowest; // the one hit in ten that steals
        Give(_hitter, EApplyType.STEAL_HP, 100);
        _mob.Health = 40;
        _mob.Damage(_hitter, EDamageType.NORMAL, 1000);
        _hitter.Health.Should().Be(5040, "the hit took the 40 the monster had");
    }

    // one plain hit in ten steals: the draw of 0 of 10 does, any other does not; the bonus is the amount in both
    [Theory]
    [InlineData(0, 5300, 2250)]
    [InlineData(1, 5000, 2000)]
    [InlineData(9, 5000, 2000)]
    public void Steal_WorksOnOneHitInTen(int draw, int expectedHp, int expectedSp)
    {
        Give(_hitter, EApplyType.STEAL_HP, 30);
        Give(_hitter, EApplyType.STEAL_SP, 25);
        _hitter.Random = new FixedRandom((min, max) => max == 10 ? draw : min);

        _mob.Damage(_hitter, EDamageType.NORMAL, 1000);

        (_hitter.Health, _hitter.Mana).Should().Be((expectedHp, expectedSp));
    }

    [Fact]
    public void Steal_NeverWorksForASkillsHit()
    {
        Give(_hitter, EApplyType.STEAL_HP, 30);
        _hitter.Random = FixedRandom.Lowest;

        _mob.Damage(_hitter, EDamageType.MELEE, 1000);

        _hitter.Health.Should().Be(5000);
    }

    [Fact]
    public void Steal_StopsAtTheMaximum()
    {
        _hitter.Random = FixedRandom.Lowest; // the one hit in ten that steals
        Give(_hitter, EApplyType.STEAL_HP, 100);
        _hitter.Health = 9900;
        _mob.Damage(_hitter, EDamageType.NORMAL, 1000);
        _hitter.Health.Should().Be(10000);
    }

    [Fact]
    public void ManaBurn_TakesTheDamageFromAPlayersSp_AndNothingFromAMonster()
    {
        Give(_hitter, EApplyType.MANA_BURN_PCT, 100);
        _target.Damage(_hitter, EDamageType.NORMAL, 300);
        _target.Mana.Should().Be(1700);

        var before = _hitter.Mana;
        _mob.Damage(_hitter, EDamageType.NORMAL, 300);
        _hitter.Mana.Should().Be(before);
    }

    [Fact]
    public void PoisonStunSlowChance_AfflictTheVictimOfAPlainHit()
    {
        Give(_hitter, EApplyType.POISON_PCT, 100);
        Give(_hitter, EApplyType.STUN_PCT, 100);
        Give(_hitter, EApplyType.SLOW_PCT, 100);
        _target.Damage(_hitter, EDamageType.NORMAL, 100);
        (_target.IsPoisoned, _target.IsStunned, _target.IsSlowed).Should().Be((true, true, true));
    }

    // the classic's lengths: a stun 2 s (4 s from a player on a monster), a slow 20 s
    [Fact]
    public void TheStunAndSlowOfAPlainHit_LastTheClassicsTime_StunTwiceAsLongOnAMonster()
    {
        Give(_hitter, EApplyType.STUN_PCT, 100);
        Give(_hitter, EApplyType.SLOW_PCT, 100);

        _target.Damage(_hitter, EDamageType.NORMAL, 100);
        _mob.Damage(_hitter, EDamageType.NORMAL, 100);

        _target.StunLeft.Should().Be(TimeSpan.FromSeconds(2), "a player");
        _mob.StunLeft.Should().Be(TimeSpan.FromSeconds(4), "a monster");
        _target.SlowLeft.Should().Be(TimeSpan.FromSeconds(20));
        _mob.SlowLeft.Should().Be(TimeSpan.FromSeconds(20));
    }

    [Fact]
    public void PoisonStunSlowChance_AreNotRolledByASkillsHit_NorByAHitThatKills_NorBelowTheChance()
    {
        Give(_hitter, EApplyType.POISON_PCT, 100);
        Give(_hitter, EApplyType.STUN_PCT, 100);
        _target.Damage(_hitter, EDamageType.MAGIC, 100);
        (_target.IsPoisoned, _target.IsStunned).Should().Be((false, false), "a skill has its own table");

        _target.Damage(_hitter, EDamageType.NORMAL, 100_000);
        _target.IsStunned.Should().BeFalse("a victim that died is not afflicted");

        _target.Health = 5000;
        Give(_hitter, EApplyType.SLOW_PCT, 5); // 100 of 100 does not fall within 5
        _target.Damage(_hitter, EDamageType.NORMAL, 100);
        _target.IsSlowed.Should().BeFalse();
    }

    [Fact]
    public void StunAndSlowChance_AreStoppedByTheImmunityOfThePlayerHit()
    {
        Give(_hitter, EApplyType.STUN_PCT, 100);
        Give(_hitter, EApplyType.SLOW_PCT, 100);
        Give(_target, EApplyType.IMMUNE_STUN, 1);
        Give(_target, EApplyType.IMMUNE_SLOW, 1);
        _target.Random = FixedRandom.Lowest; // the immunity holds 9 times in 10: this roll is one of them
        _target.Damage(_hitter, EDamageType.NORMAL, 100);
        (_target.IsStunned, _target.IsSlowed).Should().Be((false, false));
    }

    [Fact]
    public void ReflectMelee_SendsAPlainMeleeHitBack_AndNotACursesOrAKillingOne()
    {
        Give(_hitter, EApplyType.REFLECT_MELEE, 100);
        Give(_target, EApplyType.REFLECT_MELEE, 100); // the reflected hit is not reflected again
        var (life, hitterLife) = (_target.Health, _hitter.Health);
        _hitter.Damage(_target, EDamageType.NORMAL, 100);
        (life - _target.Health).Should().Be(100, "the whole hit comes back at the default share");
        (hitterLife - _hitter.Health).Should().Be(100, "and the hit itself still landed");

        life = _target.Health;
        _hitter.Damage(_target, EDamageType.MAGIC, 100);
        (life - _target.Health).Should().Be(0, "the melee bonus is not for a curse");

        _hitter.Health = 50;
        _hitter.Damage(_target, EDamageType.NORMAL, 100);
        (life - _target.Health).Should().Be(0, "a hit that kills reflects nothing");
    }

    [Fact]
    public void ReflectCurse_SendsAMagicHitBack_AndNotAPlainOne()
    {
        Give(_hitter, EApplyType.REFLECT_CURSE, 100);
        var life = _target.Health;
        _hitter.Damage(_target, EDamageType.NORMAL, 100);
        (life - _target.Health).Should().Be(0);
        _hitter.Damage(_target, EDamageType.MAGIC, 100);
        (life - _target.Health).Should().BeGreaterThan(0);
    }

    [Fact]
    public void Reflect_NeedsTheChance()
    {
        Give(_hitter, EApplyType.REFLECT_MELEE, 5); // 100 of 100 does not fall within 5
        var life = _target.Health;
        _hitter.Damage(_target, EDamageType.NORMAL, 100);
        _target.Health.Should().Be(life);
    }

    [Fact]
    public void DarkProtection_TakesItsShareOfAHitFromTheSpirit_AndTheRestHitsTheLife()
    {
        Give(_target, EApplyType.MANASHIELD, 40);
        var (life, spirit) = (_target.Health, _target.Mana);
        _target.Damage(_hitter, EDamageType.NORMAL, 200);
        (spirit - _target.Mana).Should().Be(80);
        (life - _target.Health).Should().Be(120);
    }

    [Fact]
    public void DarkProtection_StopsWhenTheSpiritIsGone_AndNeverGoesAbove100()
    {
        Give(_target, EApplyType.MANASHIELD, 250);
        _target.Mana = 30;
        var life = _target.Health;
        _target.Damage(_hitter, EDamageType.NORMAL, 100);
        _target.Mana.Should().Be(0);
        (life - _target.Health).Should().Be(70);
    }

    [Fact]
    public void ALargeBonusOfThePlainHit_DoesNotWrapTheDamage()
    {
        Give(_hitter, EApplyType.NORMAL_HIT_DAMAGE_BONUS, 2_000_000_000); // there are no caps: a sum this large is real
        _mob.Damage(_hitter, EDamageType.NORMAL, 1000);
        _mob.Dead.Should().BeTrue("the hit is at least as large as the one without the bonus");
    }

    [Fact]
    public void DamageSpRecover_GivesSpiritBackToTheOneHit()
    {
        Give(_target, EApplyType.DAMAGE_SP_RECOVER, 100);
        _target.Damage(_hitter, EDamageType.NORMAL, 100);
        _target.Mana.Should().Be(2005);
    }

    [Fact]
    public void KillRecover_GivesAShareOfTheMaximumOnAKill_AndNotOnAHitThatDoesNotKill()
    {
        Give(_hitter, EApplyType.KILL_HP_RECOVER, 100);
        Give(_hitter, EApplyType.KILL_SP_RECOVER, 100);
        _mob.Damage(_hitter, EDamageType.NORMAL, 10);
        (_hitter.Health, _hitter.Mana).Should().Be((5000, 2000), "the monster lives");

        _mob.Health = 5;
        _mob.Damage(_hitter, EDamageType.NORMAL, 10);
        (_hitter.Health, _hitter.Mana).Should().Be((6000, 2500), "10 % of 10000 and of 5000");
    }

    [Fact]
    public void NormalHitDamageBonus_RaisesAPlainHitAndNotASkillsHit()
    {
        Give(_hitter, EApplyType.NORMAL_HIT_DAMAGE_BONUS, 50);
        var before = _mob.Health;
        _mob.Damage(_hitter, EDamageType.NORMAL, 1000);
        (before - _mob.Health).Should().Be(1500);

        before = _mob.Health;
        _mob.Damage(_hitter, EDamageType.MELEE, 1000);
        (before - _mob.Health).Should().Be(1000, "a skill's hit has its own bonus");
    }

    [Fact]
    public void NormalHitDefendBonus_LowersAPlainHitOnThePlayer_UpTo99()
    {
        Give(_target, EApplyType.NORMAL_HIT_DEFEND_BONUS, 40);
        var before = _target.Health;
        _target.Damage(_mob, EDamageType.NORMAL, 1000);
        (before - _target.Health).Should().Be(600);

        Give(_target, EApplyType.NORMAL_HIT_DEFEND_BONUS, 500);
        before = _target.Health;
        _target.Damage(_mob, EDamageType.NORMAL, 1000);
        (before - _target.Health).Should().Be(10, "the cap is 99 %");
    }

    [Fact]
    public void WithoutTheBonuses_NothingMoves()
    {
        _mob.Damage(_hitter, EDamageType.NORMAL, 1000);
        _target.Damage(_hitter, EDamageType.NORMAL, 1000);
        (_hitter.Health, _hitter.Mana, _target.Mana).Should().Be((5000, 2000, 2000));
    }
}
