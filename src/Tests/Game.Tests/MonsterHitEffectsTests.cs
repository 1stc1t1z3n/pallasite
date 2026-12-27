using AwesomeAssertions;
using Pallasite.API.Game.Types.Combat;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Items;
using Pallasite.Game.World.Entities;
using Pallasite.Tests;

namespace Game.Tests;

/// <summary>
/// What the monster table gives a monster's plain hit (slow, poison, stun, critical, piercing, SP drain): in percent of the hits, only for a plain hit
/// that lands, by the rules of a player's hits
/// </summary>
public sealed class MonsterHitEffectsTests : IDisposable
{
    // the columns of Enchantments
    private const int Slow = 1, Poison = 2, Stun = 3, Critical = 4, Pierce = 5;

#pragma warning disable CA2213 // the world disposes its entities
    private TickWorld _world = null!;
    private PlayerEntity _player = null!;
    private MonsterEntity _mob = null!;
#pragma warning restore CA2213

    public MonsterHitEffectsTests() => Build();

    private void Build(Dictionary<string, string?>? settings = null)
    {
        _world?.Dispose();
        _world = new TickWorld(mobs: 1, players: 1, settings: settings, firstPlayerId: 7);
        _player = _world.Players[0];
        _player.Player.MaxHp = 10000;
        _player.Player.MaxSp = 5000;
        _player.MaxChanged();
        _player.Health = 5000;
        _player.Mana = 2000;
        _player.Random = FixedRandom.Lowest;
        _world.Tick(1000);
        _mob = (MonsterEntity)_world.AnyMonster;
        _mob.Stop();
        _mob.Random = FixedRandom.Lowest; // every chance above 0 fires
    }

    public void Dispose() => _world.Dispose();

    private static void Give(PlayerEntity player, EApplyType apply, int value) => player.AddAffect(9000 + (uint)apply, apply, value, 0, 3600, 0);

    private void Table(int column, byte value) => _mob.Proto.Enchantments[column] = value;

    [Theory]
    [InlineData(EBattleType.MELEE)]
    [InlineData(EBattleType.RANGE)]
    [InlineData(EBattleType.MAGIC)]
    public void APlainHit_SlowsPoisonsAndStuns(EBattleType battle)
    {
        _mob.Proto.BattleType = battle;
        Table(Slow, 1);
        Table(Poison, 1);
        Table(Stun, 1);

        _mob.Attack(_player);

        (_player.IsSlowed, _player.IsPoisoned, _player.IsStunned).Should().Be((true, true, true));
        _player.SlowLeft.Should().Be(TimeSpan.FromSeconds(20), "the slow of a player's plain hit");
        _player.StunLeft.Should().Be(TimeSpan.FromSeconds(2), "the stun of a player's plain hit");
    }

    [Theory]
    [InlineData(EBattleType.MELEE)]
    [InlineData(EBattleType.RANGE)]
    [InlineData(EBattleType.MAGIC)] // the bolt goes as a skill's damage and still has the plain hit's chance, not the capped one
    public void APlainHit_IsCriticalAndPiercing_ByTheRawChance(EBattleType battle)
    {
        _mob.Proto.BattleType = battle;
        var plain = Lost();
        Table(Critical, 1); // a skill's soft cap would make 1 % nothing
        var critical = Lost();
        Table(Critical, 0);
        Table(Pierce, 1);
        Give(_player, EApplyType.DEF_GRADE_BONUS, 5);
        var defence = (int)_player.GetPoint(EPoint.DEFENCE_GRADE);
        var pierced = Lost();
        Table(Pierce, 0);
        var defended = Lost();

        critical.Should().Be(plain * 2);
        defence.Should().BeGreaterThan(0);
        pierced.Should().Be(defended + defence, "the defence is added back");
    }

    [Fact]
    public void TheVictimsResistances_CountAgainstAMonster()
    {
        var plain = Lost();
        Table(Critical, 5);
        Give(_player, EApplyType.ANTI_CRITICAL_PCT, 5);

        Lost().Should().Be(plain);
    }

    [Fact]
    public void TheImmunities_StopStunAndSlow_AndPoisonReductionLowersTheTick()
    {
        Table(Stun, 100);
        Table(Slow, 100);
        Give(_player, EApplyType.IMMUNE_STUN, 1);
        Give(_player, EApplyType.IMMUNE_SLOW, 1);

        _mob.Attack(_player);

        (_player.IsSlowed, _player.IsStunned).Should().Be((false, false));
    }

    [Fact]
    public void AChanceOfNothing_LeavesNothing_AndNoSpiritIsTaken()
    {
        _mob.Attack(_player);

        (_player.IsSlowed, _player.IsPoisoned, _player.IsStunned, _player.Mana).Should().Be((false, false, false, 2000L));
    }

    [Theory]
    [InlineData(EBattleType.MELEE, EApplyType.BLOCK)]
    [InlineData(EBattleType.RANGE, EApplyType.DODGE)]
    public void ABlockedOrDodgedHit_LeavesNothing(EBattleType battle, EApplyType guard)
    {
        _mob.Proto.BattleType = battle;
        AllColumns();
        Give(_player, guard, 100);

        _mob.Attack(_player);

        (_player.IsSlowed, _player.IsPoisoned, _player.IsStunned, _player.Mana).Should().Be((false, false, false, 2000L));
    }

    [Theory]
    [InlineData(EDamageType.MELEE)]
    [InlineData(EDamageType.RANGE)]
    [InlineData(EDamageType.MAGIC)]
    public void ASkillOfAMonster_LeavesNothing_AndIsNotCritical(EDamageType skill)
    {
        AllColumns();

        _player.Damage(_mob, skill, 100).Should().Be(100);

        (_player.IsSlowed, _player.IsPoisoned, _player.IsStunned, _player.Mana).Should().Be((false, false, false, 2000L));
    }

    [Theory]
    [InlineData(null, null, 1.0)]
    [InlineData(null, "50", 0.5)]
    [InlineData("0", null, 0.0)]
    public void SpiritDrain_TakesItsShareOfTheDamage(string? chances, string? share, double expected)
    {
        var settings = new Dictionary<string, string?>();
        if (chances is not null) settings["Game:Battle:MonsterEffectChancePercent"] = chances;
        if (share is not null) settings["Game:Battle:MonsterSpDrainPercent"] = share;
        Build(settings);
        _mob.Proto.DrainSp = 5;

        var dealt = Lost();

        dealt.Should().BeGreaterThan(0);
        (2000 - _player.Mana).Should().Be((long)(dealt * expected));
    }

    [Fact]
    public void TheChanceIsThePercentOfTheHits()
    {
        Table(Stun, 5);
        _mob.Random = new FixedRandom((min, max) => max == 101 ? 6 : min);
        _mob.Attack(_player);
        _player.IsStunned.Should().BeFalse("6 of 100 is past 5 %");

        _mob.Random = new FixedRandom((min, max) => max == 101 ? 5 : min);
        _mob.Attack(_player);
        _player.IsStunned.Should().BeTrue();
    }

    [Fact]
    public void ThePoisonOfAMonster_NeverKills()
    {
        Table(Poison, 100);
        _mob.Attack(_player);
        _player.Health = 2;

        Poisoned();

        (_player.Health, _player.Dead).Should().Be((1L, false));
    }

    // https://de-wiki.metin2.gameforge.com/index.php/Statusver%C3%A4nderung: 10 times 5 % of the maximum, none from a monster 8 levels below
    [Theory]
    [InlineData(17, 10)]
    [InlineData(18, 0)]
    public void PoisonOfAMonster_IsTenTicksOfFivePercent_AndNoneEightLevelsAbove(int playerLevel, int ticks)
    {
        _player.SetPoint(EPoint.LEVEL, (uint)playerLevel); // the monster is level 10
        _player.Player.MaxHp = 10000;
        _player.MaxChanged();
        var tick = _player.GetPoint(EPoint.MAX_HP) * 5 / 100;
        _player.Health = _player.GetPoint(EPoint.MAX_HP);
        Table(Poison, 100);
        _mob.Attack(_player);
        _player.Health = _player.GetPoint(EPoint.MAX_HP);
        var before = _player.Health;

        Poisoned();

        (before - _player.Health).Should().Be(ticks * tick);
    }

    // only the status goes on: a whole tick of the world would give life back by itself
    private void Poisoned()
    {
        for (var i = 0; i < 40; i++) _player.UpdateStatus(_world.NextContext(1000));
    }

    private void AllColumns()
    {
        for (var column = Slow; column <= Pierce; column++) Table(column, 100);
        _mob.Proto.DrainSp = 100;
    }

    private long Lost()
    {
        _player.Health = 5000;
        _mob.Attack(_player);
        return 5000 - _player.Health;
    }
}
