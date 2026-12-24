using AwesomeAssertions;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Packets;
using Pallasite.Game.PlayerUtils;
using Pallasite.Game.World.Entities;
using Pallasite.Tests;

namespace Game.Tests;

/// <summary>HP_REGEN, SP_REGEN, EXP_DOUBLE_BONUS and IMMUNE_FALL: the bonuses items give and nothing used to read</summary>
public class BonusRegenTests
{
    [Theory]
    [InlineData(100, 0, 100, 100)]
    [InlineData(100, 30, 100, 130)]
    [InlineData(100, 30, 50, 115)]
    [InlineData(100, 30, 0, 100)]
    [InlineData(5015, 30, 100, 6519)]
    [InlineData(100, -20, 100, 100)]
    public void RegenStep_GrowsByTheBonus(int step, int bonus, int scale, int expected) =>
        BonusRules.Regen(step, bonus, scale).Should().Be(expected);

    [Theory]
    [InlineData(100, 0, 1, 2, 100)] // no chance: never
    [InlineData(100, 20, 20, 2, 200)] // the roll is at the chance: lucky
    [InlineData(100, 20, 21, 2, 100)]
    [InlineData(100, 100, 100, 2, 200)]
    [InlineData(100, 100, 100, 3, 300)]
    [InlineData(int.MaxValue, 100, 1, 2, int.MaxValue)] // no wrap around
    public void ExperienceChance_DoublesOnALuckyKill(int exp, int chance, int roll, int factor, int expected) =>
        BonusRules.Experience(exp, chance, roll, factor).Should().Be(expected);

    [Fact]
    public void TheRegeneration_StepIsBiggerByTheItemBonus_ForTheLifeAndForTheSp()
    {
        using var world = new TickWorld(mobs: 0, players: 2, firstPlayerId: 1000);
        var (boosted, plain) = (world.Players[0], world.Players[1]);
        foreach (var p in world.Players)
        {
            p.AddAffect(300, EApplyType.MAX_HP, 1_000_000, 0, 0, 0);
            p.AddAffect(301, EApplyType.MAX_SP, 1_000_000, 0, 0, 0);
            (p.Health, p.Mana) = (1, 1);
        }

        boosted.AddAffect(302, EApplyType.HP_REGEN, 30, 0, 0, 0);
        boosted.AddAffect(303, EApplyType.SP_REGEN, 20, 0, 0, 0);
        foreach (var c in world.Connections) c.Packets = [];

        for (var i = 0; i < 400 && plain.Health == 1; i++) world.ServerTick(10); // every 3 s

        long Step(int index, EPoint point) => world.Connections[index].Packets!.OfType<CharacterPointChange>().Single(p => p.Type == (byte)point).Amount;
        var (plainHp, plainSp) = (Step(1, EPoint.HP), Step(1, EPoint.SP));
        plainHp.Should().BeGreaterThan(15);
        Step(0, EPoint.HP).Should().Be(plainHp * 130 / 100, "30 % more life each step");
        Step(0, EPoint.SP).Should().Be(plainSp * 120 / 100, "20 % more SP each step");
        world.LoggedErrors.Should().Be(0, string.Join(" | ", world.FirstErrors));
    }

    [Fact]
    public void TheExperienceOfAKill_IsDoubled_ByTheChanceOfTheItems()
    {
        using var lucky = new TickWorld(mobs: 0, players: 1, dice: FixedRandom.Lowest, firstPlayerId: 1000);
        using var unlucky = new TickWorld(mobs: 0, players: 1, dice: FixedRandom.Highest, firstPlayerId: 1000);
        lucky.Players[0].ScaleExperience(100).Should().Be(100, "no bonus, no change");

        foreach (var world in new[] { lucky, unlucky }) world.Players[0].AddAffect(300, EApplyType.EXP_DOUBLE_BONUS, 20, 0, 0, 0);

        lucky.Players[0].ScaleExperience(100).Should().Be(200, "the roll (1) is inside the 20 % chance");
        unlucky.Players[0].ScaleExperience(100).Should().Be(100, "the roll (100) is outside it");
    }

    [Fact]
    public void AFallImmunePlayer_IsNotThrown_AndOneWithoutIsAsync()
    {
        using var world = new TickWorld(mobs: 0, players: 2, dice: FixedRandom.Lowest, ground: _ => EMapAttributes.NONE, firstPlayerId: 1000);
        var (immune, plain) = (world.Players[0], world.Players[1]);
        immune.AddAffect(300, EApplyType.IMMUNE_FALL, 1, 0, 0, 0);
        var (ix, px) = (immune.PositionX, plain.PositionX);

        plain.Push(plain.PositionX - 500, plain.PositionY, 500).Should().BeTrue("a player without the immunity slides");
        immune.Push(immune.PositionX - 500, immune.PositionY, 500).Should().BeFalse("the fall immunity keeps him on his feet");

        plain.PositionX.Should().NotBe(px);
        immune.PositionX.Should().Be(ix);
    }

    /// <summary>The attacker's client moved the victim on its screen and claimed the place; the server refused the push, so it must tell the true place</summary>
    [Fact]
    public void ARefusedKnockback_TellsTheAttacker_WhereTheVictimReallyIs()
    {
        using var world = new TickWorld(mobs: 0, players: 2, dice: FixedRandom.Lowest, ground: _ => EMapAttributes.NONE, firstPlayerId: 1000);
        var (owner, victim) = (world.Players[0], world.Players[1]);
        (victim.PositionX, victim.PositionY) = (owner.PositionX + 100, owner.PositionY);
        var pvp = world.Get<Pallasite.Game.PvpManager>();
        pvp.Request(owner, victim);
        pvp.Request(victim, owner);
        pvp.IsDueling(owner).Should().BeTrue("the set-up is a duel");
        victim.AddAffect(300, EApplyType.IMMUNE_FALL, 1, 0, 0, 0);
        victim.RecordHit(owner);
        var (x, y) = (victim.PositionX, victim.PositionY);
        world.Connections[0].Packets = [];
        world.Connections[1].Packets = [];

        var data = BitConverter.GetBytes(victim.Vid).Concat(BitConverter.GetBytes(x + 500)).Concat(BitConverter.GetBytes(y)).ToArray();
        owner.QueueForTheTick(new PlayerInbox.Item(new SyncPosition { Data = data }, 0, 0)).Should().BeTrue();
        world.Tick(0);

        (victim.PositionX, victim.PositionY).Should().Be((x, y), "not thrown");
        var told = world.Connections[0].Packets!.OfType<SyncPositionOut>().Should().ContainSingle("the attacker is told the real place").Subject;
        (BitConverter.ToUInt32(told.Data, 0), BitConverter.ToInt32(told.Data, 4), BitConverter.ToInt32(told.Data, 8)).Should().Be((victim.Vid, x, y));
        world.Connections[1].Packets!.OfType<SyncPositionOut>().Should().BeEmpty("nobody else saw him move");
    }
}
