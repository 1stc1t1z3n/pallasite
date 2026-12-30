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

    /// <summary>The four classes draw from their own skills only (the forgetting books)</summary>
    [Fact]
    public void TheBooksOfTheFourClasses_HoldNoLycanSkill() =>
        PlayerSkills.ClassSkills.Should().HaveCount(48).And.NotContain(LycanSkills.Ids);
}
