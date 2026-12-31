using AwesomeAssertions;
using Pallasite.API.Game.Types.Skills;
using Pallasite.Game.Skills;
using Xunit;

namespace Game.Tests;

/// <summary>The rows of the Lycan's skills give the tables of the public pages (https://de-wiki.metin2.gameforge.com, one page a skill)</summary>
public sealed class LycanSkillsTests
{
    /// <summary>
    /// The pages' tables are of level 120 with VIT, INT and DEX 90, STR 16 and an attack value of 510, at skill levels 1, M1, G1 and P
    /// </summary>
    private static int Of(string formula, int level)
    {
        var variables = new SkillFormulaVariables
        {
            K = SkillFormula.ClassSkillK(level, 1), Atk = 510, Str = 16, Dex = 90, Con = 90, Iq = 90
        };
        SkillFormula.TryEvaluate(formula, variables, out var value).Should().BeTrue(formula);
        return (int)value;
    }

    private static int[] Table(string formula) => [Of(formula, 1), Of(formula, 20), Of(formula, 30), Of(formula, 40)];

    private static Pallasite.API.Core.Models.SkillData Row(ESkill id) => LycanSkills.Rows.Single(x => x.Id == id);

    [Theory]
    [InlineData(ESkill.SHRED, 569, 649, 706, 782, 12, 5)]
    [InlineData(ESkill.WOLF_BREATH, 1067, 1495, 1799, 2207, 20, 10)]
    [InlineData(ESkill.WOLF_CLAW, 1568, 1917, 2164, 2497, 12, 5)]
    [InlineData(ESkill.WOLF_POUNCE, 597, 1389, 1951, 2707, 12, 5)]
    public void TheDamage_IsThePagesTable(ESkill id, int l1, int m1, int g1, int p, int wait, int targets)
    {
        var row = Row(id);
        Table(row.PointPoly).Should().Equal(-l1, -m1, -g1, -p);
        (row.CooldownPoly, row.MaxHit).Should().Be((wait.ToString(System.Globalization.CultureInfo.InvariantCulture), (short)targets));
    }

    [Theory]
    [InlineData(ESkill.SHRED, 45, 90, 122, 165)]
    [InlineData(ESkill.WOLF_BREATH, 46, 100, 138, 190)]
    [InlineData(ESkill.WOLF_CLAW, 45, 90, 122, 165)]
    [InlineData(ESkill.WOLF_POUNCE, 45, 90, 122, 165)]
    [InlineData(ESkill.CRIMSON_WOLF_SOUL, 32, 140, 216, 320)]
    [InlineData(ESkill.INDIGO_WOLF_SOUL, 91, 190, 260, 355)]
    public void TheSpCost_IsThePagesTable(ESkill id, int l1, int m1, int g1, int p) =>
        Table(Row(id).SpCostPoly).Should().Equal(l1, m1, g1, p);

    [Fact]
    public void TheSouls_ArePagesTables()
    {
        var crimson = Row(ESkill.CRIMSON_WOLF_SOUL);
        Table(crimson.PointPoly).Should().Equal(25, 193, 312, 473);
        Table(crimson.PointPoly2).Should().Equal(1, 5, 8, 11);
        Table(crimson.DurationSpCostPoly).Should().Equal(3, 13, 20, 30);
        Table(crimson.DurationPoly).Should().Equal(48, 75, 94, 120);
        var indigo = Row(ESkill.INDIGO_WOLF_SOUL);
        Table(indigo.PointPoly).Should().Equal(1, 10, 16, 25);
        Table(indigo.PointPoly2).Should().Equal(1, 6, 9, 13);
        (indigo.DurationPoly, indigo.CooldownPoly).Should().Be(("200", "300"));
    }

    [Fact]
    public void TheClawsCut_AndTheChanceToBleed()
    {
        int[] levels = [1, 20, 30, 40];
        levels.Select(x => LycanSkills.Claw(SkillFormula.ClassSkillK(x, 1))).Should().Equal((1, 1), (15, 5), (24, 8), (37, 12));
        levels.Select(x => LycanSkills.BleedChance(SkillFormula.ClassSkillK(x, 1))).Should().Equal(5, 12, 17, 23);
    }

    /// <summary>Ten bites of a monster of 100 000 life: 80 % of an ordinary one, 25 % of a boss, 1 % of a king; a player loses 50 % at most</summary>
    [Theory]
    [InlineData(0, 8000)]
    [InlineData(4, 2500)]
    [InlineData(5, 100)]
    [InlineData(null, 5000)]
    public void ABite_IsOfOurPoisonsRate(int? rank, int bite) =>
        LycanSkills.Bite(100_000, rank, new Pallasite.Game.Extensions.SkillsOptions()).Should().Be(bite);

    [Fact]
    public void ResistanceToBleeding_LowersAPlayersBite_AndNeverToNothing()
    {
        var options = new Pallasite.Game.Extensions.SkillsOptions();
        LycanSkills.Bite(100_000, null, options, 5).Should().Be(4500);
        LycanSkills.Bite(100_000, null, options, 500).Should().Be(100);
        LycanSkills.Bite(100_000, 0, options, 500).Should().Be(8000); // a monster has no resistance to it
    }

    /// <summary>A jump's reach counts with nothing saved, is spent as it is covered, is not added to what is saved, and ends after its time</summary>
    [Fact]
    public void AJumpsReach_IsTakenOnce_AndOnlyForItsTime()
    {
        var check = new Pallasite.Game.World.MovementValidator(0, 0);
        check.Check(1500, 0, 0, 0.45, null).Should().Be(Pallasite.Game.World.MovementVerdict.Accepted); // the 1350 saved, and the slack
        check.Leap(3000, 0, 800, 0);
        check.Check(1900, 0, 1, 0.45, null).Should().Be(Pallasite.Game.World.MovementVerdict.Accepted);
        check.Check(2300, 0, 2, 0.45, null).Should().Be(Pallasite.Game.World.MovementVerdict.Accepted); // the other half
        check.Check(3100, 0, 3, 0.45, null).Should().Be(Pallasite.Game.World.MovementVerdict.Corrected);

        var late = new Pallasite.Game.World.MovementValidator(0, 0);
        late.Check(1500, 0, 0, 0.45, null).Should().Be(Pallasite.Game.World.MovementVerdict.Accepted);
        late.Leap(1500, 3000, 800, 0);
        // the time of the jump is over: only what refilled since counts
        late.Check(1500, 1500, Pallasite.Game.World.MovementValidator.LeapMs, 0.1, null).Should().Be(Pallasite.Game.World.MovementVerdict.Corrected);

        var full = new Pallasite.Game.World.MovementValidator(0, 0);
        full.Leap(3000, 0, 800, 0);
        full.Check(1700, 0, 0, 0.45, null).Should().Be(Pallasite.Game.World.MovementVerdict.Corrected); // over what is saved: the reach is not on top
    }

    /// <summary>A jump counts towards its victim only, and not past it; another step leaves it unused</summary>
    [Fact]
    public void AJumpsReach_CountsOnlyTowardsItsVictim()
    {
        var check = new Pallasite.Game.World.MovementValidator(0, 0);
        check.Check(1500, 0, 0, 0.45, null).Should().Be(Pallasite.Game.World.MovementVerdict.Accepted);
        check.Leap(2000, 0, 800, 0); // the victim 500 ahead
        check.Check(1500, 600, 1, 0.45, null).Should().Be(Pallasite.Game.World.MovementVerdict.Corrected); // another way
        check.Check(2200, 0, 2, 0.45, null).Should().Be(Pallasite.Game.World.MovementVerdict.Ignored); // past it
        check.Check(900, 0, 3, 0.45, null).Should().Be(Pallasite.Game.World.MovementVerdict.Ignored); // back
        check.Check(2000, 0, 4, 0.45, null).Should().Be(Pallasite.Game.World.MovementVerdict.Accepted);
    }

    /// <summary>The four classes draw from their own skills only (the forgetting books)</summary>
    [Fact]
    public void TheBooksOfTheFourClasses_HoldNoLycanSkill() =>
        PlayerSkills.ClassSkills.Should().HaveCount(48).And.NotContain(LycanSkills.Ids);
}
