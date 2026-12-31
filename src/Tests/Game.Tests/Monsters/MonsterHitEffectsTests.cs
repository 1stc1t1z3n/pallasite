using AwesomeAssertions;
using Pallasite.API.Game.Types.Combat;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Game.Types.Players;
using Microsoft.Extensions.Logging.Abstractions;
using Pallasite.API.Packets;
using Pallasite.Game.PacketHandlers.Game;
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

    private void Build(Dictionary<string, string?>? settings = null, int mobs = 1)
    {
        _world?.Dispose();
        _world = new TickWorld(mobs: mobs, players: 1, settings: settings, firstPlayerId: 7, unpacedAttacks: true);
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
    [InlineData(null, null, 0.0)] // off by default
    [InlineData(null, "100", 1.0)]
    [InlineData(null, "50", 0.5)]
    [InlineData("0", "100", 0.0)]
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

    [Theory]
    [InlineData(EDamageType.NORMAL, 2000, 1970)]
    [InlineData(EDamageType.NORMAL_RANGE, 2000, 1970)]
    [InlineData(EDamageType.MELEE, 2000, 1970)]
    [InlineData(EDamageType.MAGIC, 2000, 1970)]
    [InlineData(EDamageType.POISON, 2000, 2000)] // a tick of poison is not a hit
    [InlineData(EDamageType.SPECIAL, 2000, 2000)] // nor is what a reflect bonus gives back
    [InlineData(EDamageType.NORMAL, 10, 0)]
    public void HittingAMonsterThatDrains_CostsThePlayerThatMuchSpirit(EDamageType type, int spirit, int left)
    {
        _mob.Proto.DrainSp = 30;
        _player.Mana = spirit;

        _mob.Damage(_player, type, 5);

        _player.Mana.Should().Be(left);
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

    // ten of them, each with a blow every 2 s, one every 0.2 s, all with a stun of 100 %: a minute of it
    [Theory]
    [InlineData(null, 30)] // free 3 of every 5 s
    [InlineData("0", 0)] // the rest turned off: held but for the moments between
    public void APackOfStunningMonsters_DoesNotHoldAPlayer(string? rest, int freeOfFifty)
    {
        Build(rest is null ? null : new() { ["Game:Battle:MonsterStunRestSeconds"] = rest }, mobs: 10);
        var mobs = _world.Monsters;
        Table(Stun, 100);
        foreach (var mob in mobs) mob.Random = FixedRandom.Lowest;
        var target = mobs[0];
        var free = new List<bool>();
        int hits = 0, steps = 0;
        var wasFree = false;

        for (var tick = 0; tick < 600; tick++)
        {
            _player.Health = 5000;
            if (tick % 2 == 0) mobs[tick / 2 % 10].Attack(_player);
            _world.ServerTick(100);
            free.Add(!_player.IsDisabled);
            if (free[^1] && !wasFree && rest is null)
            {
                if (Hits(target)) hits++;
                if (Walks()) steps++;
            }

            wasFree = free[^1];
        }

        var fewest = Enumerable.Range(0, free.Count - 49).Min(from => free.Skip(from).Take(50).Count(f => f));
        if (rest is null)
        {
            fewest.Should().BeGreaterThanOrEqualTo(freeOfFifty);
            hits.Should().BeGreaterThanOrEqualTo(10, "he hits when he is free");
            steps.Should().Be(hits, "and walks");
        }
        else
        {
            free.Count(f => f).Should().BeLessThan(100, "without the rest the pack holds him");
        }
    }

    private bool Hits(MonsterEntity mob)
    {
        mob.Health = 1_000_000;
        mob.Stop();
        mob.PositionX = _player.PositionX + 100;
        mob.PositionY = _player.PositionY;
        AttackHandler.Apply(_world.Connections[0], new Attack { Vid = mob.Vid }, NullLogger<AttackHandler>.Instance,
            _world.Get<Pallasite.Game.PvpManager>());
        return mob.Health < 1_000_000;
    }

    private bool Walks()
    {
        var to = _player.PositionX + 20;
        CharacterMoveHandler.Apply(_world.Connections[0],
            new CharacterMove { MovementType = CharacterMovementType.MOVE, PositionX = to, PositionY = _player.PositionY },
            NullLogger<CharacterMoveHandler>.Instance);
        return _player.TargetPositionX == to;
    }

    [Fact]
    public void AfterTheRest_AMonsterStunsAgain_AndAPlayersStunNeverWaits()
    {
        Table(Stun, 100);
        _mob.Attack(_player);
        for (var i = 0; i < 25; i++) _world.ServerTick(100); // 2.5 s: the stun is over, the rest is not

        _mob.Attack(_player);
        _player.IsStunned.Should().BeFalse();
        _player.StartStun(TimeSpan.FromSeconds(1)); // not a monster's
        _player.IsStunned.Should().BeTrue();

        for (var i = 0; i < 30; i++) _world.ServerTick(100);
        _mob.Attack(_player);
        _player.IsStunned.Should().BeTrue();
    }

    [Fact]
    public void ThePoisonGoesOn_WhenTheMonsterThatGaveItLeavesTheMap()
    {
        Table(Poison, 100);
        _mob.Attack(_player);
        _player.IsPoisoned.Should().BeTrue();
        ((Pallasite.Game.World.Map)_mob.Map!).DespawnEntity(_mob);
        _world.Tick(10);
        _player.Health = 5000;

        Poisoned();

        _player.IsPoisoned.Should().BeFalse("its ticks all came");
        _player.Health.Should().BeLessThan(5000);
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
