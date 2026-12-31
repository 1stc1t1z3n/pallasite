using AwesomeAssertions;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Combat;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Items;
using Pallasite.Game;
using Pallasite.Game.Matches;
using Pallasite.Game.World.Entities;
using Pallasite.Tests;

#pragma warning disable CA2213 // the players are the world's, which is disposed

namespace Game.Tests;

/// <summary>
/// The order of everything in one plain hit (docs/design/items/item-bonuses.md, "One plain hit"), all the bonuses together on one hit, and the reflection of a hit in a duel, a
/// match and a safe zone
/// </summary>
public sealed class HitOrderTests : IDisposable
{
    private TickWorld _world = null!;
    private PlayerEntity _hitter = null!, _target = null!;
    private bool _zone;

    public void Dispose() => _world.Dispose();

    private void Start(int players = 2, Random? dice = null)
    {
        _world = new TickWorld(mobs: 1, players: players, unpacedAttacks: true, firstPlayerId: 7, dice: dice,
            ground: _ => _zone ? EMapAttributes.NON_PVP : EMapAttributes.NONE);
        (_hitter, _target) = (_world.Players[0], _world.Players[1]);
        foreach (var p in _world.Players)
        {
            p.Player.MaxHp = 10000;
            p.Player.MaxSp = 5000;
            p.MaxChanged();
            p.Health = 5000;
            p.Mana = 2000;
            p.Random = FixedRandom.Lowest; // every chance fires
        }

        _world.Tick(1000); // they see each other
    }

    private void Duel()
    {
        var pvp = _world.Get<PvpManager>();
        pvp.Request(_hitter, _target);
        pvp.Request(_target, _hitter);
        pvp.InDuel(_hitter, _target).Should().BeTrue();
    }

    private static void Give(PlayerEntity player, EApplyType apply, int value) => player.AddAffect(9000 + (uint)apply, apply, value, 0, 3600, 0);

    /// <summary>
    /// One plain hit of 100 with every bonus on, worked by hand: the stun rolls first and lands; the reflection is taken of the 100 so far; the critical x2 = 200; the steal takes
    /// 50 % of the 200 (the thief's life is at its maximum, so his 100 is lost, and the victim's life loses 100 on top; his spirit 100 loses 50 on top, the thief gets 50); the attacker's
    /// plain-hit bonus +50 % = 300; the victim's -50 % = 150; the dark protection takes 40 % = 60 from the spirit, so the life takes 90; the spirit that was stolen is taken
    /// from what is left (40); the burn finds none; the spirit given back is 5; the reflection sends the 100 back
    /// </summary>
    [Fact]
    public void OnePlainHit_WithEveryBonus_HasTheDocumentedOrder()
    {
        Start();
        Duel();
        Give(_hitter, EApplyType.CRITICAL_PCT, 100);
        Give(_hitter, EApplyType.NORMAL_HIT_DAMAGE_BONUS, 50);
        Give(_hitter, EApplyType.STEAL_HP, 50);
        Give(_hitter, EApplyType.STEAL_SP, 50);
        Give(_hitter, EApplyType.MANA_BURN_PCT, 100);
        Give(_hitter, EApplyType.STUN_PCT, 100);
        Give(_target, EApplyType.NORMAL_HIT_DEFEND_BONUS, 50);
        Give(_target, EApplyType.MANASHIELD, 40);
        Give(_target, EApplyType.DAMAGE_SP_RECOVER, 100);
        Give(_target, EApplyType.REFLECT_MELEE, 100);
        _hitter.Health = 10000;
        _target.Mana = 100;

        _target.Damage(_hitter, EDamageType.NORMAL, 100).Should().Be(90, "the life took 90 of the 150");

        _target.Health.Should().Be(5000 - 90 - 100, "the damage and the 100 the steal took on top");
        _target.Mana.Should().Be(5, "100 - 60 (shield) - 40 (the spirit stolen, what was left) + 5 (recovery, after)");
        _hitter.Mana.Should().Be(2000 + 50);
        _hitter.Health.Should().Be(10000 - 100, "the steal found the life full; the reflection is of the 100 before the critical");
        _target.IsStunned.Should().BeTrue();
    }

    /// <summary>The steal is of the damage so far (after the critical, before the percent steps), so the part the dark protection moves to the spirit later does not lower it</summary>
    [Fact]
    public void Steal_IsOfTheDamageSoFar_NotOfWhatTheLifeTookAtTheEnd()
    {
        Start();
        Duel();
        Give(_hitter, EApplyType.STEAL_HP, 100);
        Give(_target, EApplyType.MANASHIELD, 50);
        _hitter.Health = 1000;

        _target.Damage(_hitter, EDamageType.NORMAL, 200);

        _hitter.Health.Should().Be(1200, "100 % of the 200 of the hit, whatever the dark protection moves afterwards");
    }

    private void GiveTheHitBonusesToTheOneWhoDoesNotFeedOnThem()
    {
        // _hitter has all three bonuses of a hit and a life that is not full; _target would get its spirit back when hit
        foreach (var apply in new[] { EApplyType.STEAL_HP, EApplyType.STEAL_SP, EApplyType.MANA_BURN_PCT }) Give(_hitter, apply, 100);
        Give(_target, EApplyType.DAMAGE_SP_RECOVER, 100);
        _hitter.Health = 1000;
        _hitter.Mana = 1000;
    }

    private void NothingWasStolen(int hitterLife, long targetSpirit, long hitterSpirit)
    {
        _hitter.Health.Should().Be(hitterLife, "no steal of life");
        _hitter.Mana.Should().Be(hitterSpirit, "no steal of spirit");
        _target.Mana.Should().Be(targetSpirit, "no burn and no spirit given back");
    }

    [Theory]
    [InlineData(EDamageType.POISON)]
    [InlineData(EDamageType.FIRE)]
    [InlineData(EDamageType.MELEE)]
    [InlineData(EDamageType.RANGE)]
    [InlineData(EDamageType.MAGIC)]
    public void ATickOrASkillsHit_GivesNoStealNoBurnAndNoSpiritBack(EDamageType kind)
    {
        Start();
        Duel();
        GiveTheHitBonusesToTheOneWhoDoesNotFeedOnThem();
        var targetSpirit = _target.Mana;

        _target.Damage(_hitter, kind, 100);

        NothingWasStolen(1000, targetSpirit, 1000);
    }

    [Fact]
    public void AReflectedHit_GivesNoStealNoBurnAndNoSpiritBack()
    {
        Start();
        Duel();
        // _hitter hits _target, who reflects it: the reflected hit has _target as its attacker and _hitter as its victim
        foreach (var apply in new[] { EApplyType.STEAL_HP, EApplyType.STEAL_SP, EApplyType.MANA_BURN_PCT }) Give(_target, apply, 100);
        Give(_target, EApplyType.REFLECT_MELEE, 100);
        Give(_hitter, EApplyType.DAMAGE_SP_RECOVER, 100);
        _target.Health = 1000;
        _target.Mana = 1000;
        var hitterSpirit = _hitter.Mana;

        _target.Damage(_hitter, EDamageType.NORMAL, 100);

        _hitter.Health.Should().Be(5000 - 100, "the reflected hit landed");
        _target.Health.Should().Be(1000 - 100, "the hit took the target's life and the reflected hit stole none of it back");
        _target.Mana.Should().Be(1000, "no steal of spirit");
        _hitter.Mana.Should().Be(hitterSpirit, "no burn, and no spirit given back by the reflected hit");
    }

    [Fact]
    public void AReflectionThatKillsTheAttacker_EndsTheDuelAsAnyKillDoes()
    {
        Start();
        Duel();
        Give(_target, EApplyType.REFLECT_MELEE, 100);
        _hitter.Health = 50;

        _target.Damage(_hitter, EDamageType.NORMAL, 100);

        _hitter.Dead.Should().BeTrue("the hit comes back on a hitter with 50 life");
        _target.Dead.Should().BeFalse();
        _world.Get<PvpManager>().InDuel(_hitter, _target).Should().BeFalse("the duel ended with the death");
    }

    [Fact]
    public void AReflectionThatKillsInAMatch_IsNoMurderAndNoDuel_AsAnyKillInIt()
    {
        Start(players: 3, dice: new FixedRandom((_, max) => max));
        var (a1, b1) = (_hitter, _world.Players[2]);
        for (var i = 0; i < _world.Players.Count; i++) _world.Players[i].Player.Id = (uint)(101 + i); // the test world gives all the same id
        a1.Player.Empire = b1.Player.Empire;
        var match = new Match(1, [a1.Player.Id, _world.Players[1].Player.Id], [b1.Player.Id]) { State = MatchState.Round };
        _world.Get<MatchRegistry>().Add(match).Should().BeTrue();
        foreach (var p in new[] { a1, b1 }) p.Random = FixedRandom.Lowest;
        Give(b1, EApplyType.REFLECT_MELEE, 100);
        a1.Health = 50;
        var alignment = (a1.Alignment, b1.Alignment);

        b1.Damage(a1, EDamageType.NORMAL, 100);

        a1.Dead.Should().BeTrue();
        (a1.Alignment, b1.Alignment).Should().Be(alignment, "a kill in a match is no murder");
        _world.Get<PvpManager>().InDuel(a1, b1).Should().BeFalse();
    }

    [Fact]
    public void AReflection_NeverHurtsAnAttackerInASafeZone()
    {
        Start();
        Duel();
        Give(_target, EApplyType.REFLECT_MELEE, 100);
        var life = _hitter.Health;
        _zone = true; // the ground is a safe zone from now on, for both

        _target.BonusesOfReflect(_hitter, EDamageType.NORMAL, 100);

        _hitter.Health.Should().Be(life);
    }
}
