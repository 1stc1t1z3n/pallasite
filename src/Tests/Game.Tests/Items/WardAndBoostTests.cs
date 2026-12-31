using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using NSubstitute;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Players;
using Pallasite.API.Game.Types.Skills;
using Pallasite.Game.Extensions;
using Pallasite.Game.Skills;
using Pallasite.Game.World.Entities;
using Pallasite.Tests;

namespace Game.Tests;

/// <summary>The seventh and eighth skills: the published shares, the settings, the numbers of the table, and what unlearns them</summary>
public sealed class WardAndBoostTests : IDisposable
{
    private readonly List<IDisposable> _toDispose = [];

    public void Dispose()
    {
        foreach (var d in _toDispose) d.Dispose();
    }

    // skill levels 1, M1 (20), G1 (30) and P (40): the wiki's 1.2, 12, 19.7 and 30 %, and 0.8, 8, 13.1 and 20 %
    [Theory]
    [InlineData(1, 120, 80)]
    [InlineData(20, 1200, 800)]
    [InlineData(30, 1968, 1312)]
    [InlineData(40, 3000, 2000)]
    public void WardAndBoost_AtThePublishedLevels(int level, int less, int more)
    {
        WardAndBoost.Damage(10_000, 0, 20, level, 30).Should().Be(10_000 - less);
        WardAndBoost.Damage(10_000, level, 20, 0, 30).Should().Be(10_000 + more);
    }

    [Fact]
    public void BoostThenWard_AndTheMaximumsOfTheSettings()
    {
        WardAndBoost.Damage(1000, 40, 20, 40, 30).Should().Be(840);
        WardAndBoost.Damage(1000, 40, 10, 40, 15).Should().Be(935);
        WardAndBoost.Damage(1000, 0, 20, 0, 30).Should().Be(1000);
        WardAndBoost.Damage(0, 40, 20, 40, 30).Should().Be(0);
    }

    [Fact]
    public void Options_RefuseAShareOutOfRangeAndOneItemUsedTwice()
    {
        new WardAndBoostOptions().IsValid.Should().BeTrue();
        new WardAndBoostOptions { WardMaxPercent = 101 }.IsValid.Should().BeFalse();
        new WardAndBoostOptions { BoostMaxPercent = -1 }.IsValid.Should().BeFalse();
        new WardAndBoostOptions { WardManualId = 5, WardBookId = 5 }.IsValid.Should().BeFalse();
        new WardAndBoostOptions { WardManualId = 5 }.IsWindowItem(5).Should().BeFalse("the option is off");
        new WardAndBoostOptions { WardBookId = 5 }.BookOf(5).Should().BeNull("the option is off");
    }

    [Fact]
    public async Task ARowOfTheTableWithOneOfTheNumbers_StopsTheStart_OnlyWithTheOptionOnAsync()
    {
        var table = Substitute.For<ISkillManager>();
        table.GetSkill(ESkill.BOOST_AMBUSH).Returns(new SkillData { Id = ESkill.BOOST_AMBUSH, Name = "Other" });
        var off = new SkillsOptions();
        var on = new SkillsOptions { WardAndBoost = { Enabled = true } };

        await new WardAndBoostNumbers(table, Options.Create(off)).LoadAsync(TestContext.Current.CancellationToken);
        var start = () => new WardAndBoostNumbers(table, Options.Create(on)).LoadAsync(TestContext.Current.CancellationToken);

        await start.Should().ThrowAsync<InvalidOperationException>().WithMessage("*233*");
    }

    private (TickWorld World, PlayerEntity Sura, PlayerSkills Skills) Sura()
    {
        var finger = new SkillData
        {
            Id = ESkill.FINGER_STRIKE, Number = (int)ESkill.FINGER_STRIKE, Type = ESkillCategoryType.SURA_SKILLS, MaxLevel = 1, Flags = ESkillFlags.ATTACK,
            PointPoly = "-40", SkillType = ESkillType.NORMAL, CooldownPoly = "0"
        };
        var world = new TickWorld(mobs: 1, players: 1, unpacedAttacks: true, configure: services =>
        {
            var manager = Substitute.For<ISkillManager, ILoadable>();
            manager.GetSkill(ESkill.FINGER_STRIKE).Returns(finger);
            services.Replace(ServiceDescriptor.Singleton(manager));
        });
        _toDispose.Add(world);
        var player = world.Players[0];
        player.Player.PlayerClass = EPlayerClassGendered.SURA_MALE;
        player.SetPoint(EPoint.LEVEL, 30);
        player.Skills.SetSkillGroup(ESkillGroup.BRANCH_A);
        player.Skills.SetLevel(ESkill.FINGER_STRIKE, ESkillLevel.NORMAL17);
        var skills = (PlayerSkills)player.Skills;
        skills.WardOptions.Enabled = true;
        return (world, player, skills);
    }

    [Fact]
    public void APoint_NeedsTheManualFirst_AndGoesInLikeInAClassSkill()
    {
        var (_, player, skills) = Sura();
        player.SetPoint(EPoint.SKILL, 3);

        skills.SkillUp(ESkill.WARD_AMBUSH);
        skills.GetSkillLevel(ESkill.WARD_AMBUSH).Should().Be(ESkillLevel.UNLEARNED);
        player.GetPoint(EPoint.SKILL).Should().Be(3);

        skills.Grant(ESkill.WARD_AMBUSH);
        skills.SkillUp(ESkill.WARD_AMBUSH);
        skills.GetSkillLevel(ESkill.WARD_AMBUSH).Should().Be((ESkillLevel)2);
        player.GetPoint(EPoint.SKILL).Should().Be(2);
    }

    /// <summary>With a yang unit in flight the player's row waits: the point taken would not be saved with its count, and could be refunded twice</summary>
    [Fact]
    public void APoint_IsNotTaken_WhileThePlayersRowIsHeld()
    {
        var (_, player, skills) = Sura();
        skills.Grant(ESkill.WARD_AMBUSH);
        player.SetPoint(EPoint.SKILL, 3);

        player.BeginYang();
        skills.SkillUp(ESkill.WARD_AMBUSH);
        skills.GetSkillLevel(ESkill.WARD_AMBUSH).Should().Be((ESkillLevel)1);
        player.GetPoint(EPoint.SKILL).Should().Be(3);

        player.EndYang();
        skills.SkillUp(ESkill.WARD_AMBUSH);
        skills.GetSkillLevel(ESkill.WARD_AMBUSH).Should().Be((ESkillLevel)2);
    }

    [Theory]
    [InlineData(ESkill.WARD_AMBUSH)]
    [InlineData(ESkill.BOOST_FINGER_STRIKE)]
    public void From17_ItCanJumpToMaster_AsAClassSkill(ESkill id)
    {
        var (_, player, skills) = Sura();
        skills.Grant(id);
        skills.SetLevel(id, ESkillLevel.NORMAL17 - 1);
        player.SetPoint(EPoint.SKILL, 1);
        player.Random = new EveryDrawLands();

        skills.SkillUp(id);

        skills.GetSkillLevel(id).Should().Be(ESkillLevel.MASTER_M1);
    }

    private sealed class EveryDrawLands : Random
    {
        public override int Next(int minValue, int maxValue) => minValue;
    }

    [Fact]
    public void WithTheOptionOff_NothingGoesIntoThem()
    {
        var (_, player, skills) = Sura();
        skills.Grant(ESkill.WARD_AMBUSH);
        skills.WardOptions.Enabled = false;
        player.SetPoint(EPoint.SKILL, 3);

        skills.SkillUp(ESkill.WARD_AMBUSH);
        skills.LearnSkillByBook(ESkill.WARD_AMBUSH).Should().BeFalse();
        skills.SoulStoneTrains(ESkill.WARD_AMBUSH).Should().BeFalse();

        skills.GetSkillLevel(ESkill.WARD_AMBUSH).Should().Be((ESkillLevel)1, "what he has stays");
        player.GetPoint(EPoint.SKILL).Should().Be(3);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ForgettingTheSkills_OrAnotherPath_UnlearnsThem(bool otherPath)
    {
        var (_, player, skills) = Sura();
        skills.Grant(ESkill.WARD_AMBUSH);
        skills.Grant(ESkill.BOOST_FINGER_STRIKE);
        player.SetPoint(EPoint.SKILL, 3);

        if (otherPath) skills.SetSkillGroup(ESkillGroup.BRANCH_B);
        else skills.ClearSkills();

        skills[ESkill.WARD_AMBUSH]!.Level.Should().Be(ESkillLevel.UNLEARNED, "the row stays, so the save writes it over");
        skills[ESkill.BOOST_FINGER_STRIKE]!.Level.Should().Be(ESkillLevel.UNLEARNED);
        // forgetting all gives back every point of the levels, a ward's too; another path gives back none, as for the class skills
        player.GetPoint(EPoint.SKILL).Should().Be(otherPath ? 3 : player.GetPoint(EPoint.LEVEL) - 1);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AMonster_TakesTheSameWithAndWithoutTheBoost(bool option)
    {
        var (world, player, skills) = Sura();
        skills.WardOptions.Enabled = option;
        var monster = world.Monsters[0];
        monster.Health = 100_000;
        monster.PositionX = player.PositionX + 50;
        monster.PositionY = player.PositionY;
        world.Tick(100d);

        long Hit()
        {
            var before = monster.Health;
            skills.UseActiveSkill(ESkill.FINGER_STRIKE, monster).Should().BeTrue();
            skills.HitWithSkill(ESkill.FINGER_STRIKE, monster, false).Should().BeTrue();
            return before - monster.Health;
        }

        var plain = Hit();
        skills.Grant(ESkill.BOOST_FINGER_STRIKE);
        skills.SetLevel(ESkill.BOOST_FINGER_STRIKE, ESkillLevel.PERFECT_MASTER_P);

        Hit().Should().Be(plain);
        plain.Should().BePositive();
    }
}
