using AwesomeAssertions;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Game.World;
using Pallasite.Core.Event;
using Pallasite.Game;
using Pallasite.Game.Extensions;
using Pallasite.Game.Mining;
using Xunit;

namespace Game.Tests;

/// <summary>Mining (docs/design/items/mining.md): the tables of the rules, the file and the options, and the draw of a dig</summary>
public class MiningRulesTests
{
    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 1)]
    [InlineData(4, 1)]
    [InlineData(5, 2)]
    [InlineData(37, 10)]
    [InlineData(39, 10)]
    [InlineData(40, 11)]
    [InlineData(99, 11)]
    public void TheSkill_GivesOnePercentPerFourLevelsOrPart_ElevenAtForty(int level, int percent) =>
        MiningRules.SkillPercent(level).Should().Be(percent);

    [Theory]
    [InlineData(0, 0, 23)]
    [InlineData(0, 40, 34)]
    [InlineData(5, 20, 20 + 20 + 5)]
    [InlineData(9, 40, 81)]
    public void TheChanceOfOre_IsTwentyPlusThePickaxePlusTheSkill(int grade, int skill, int percent) =>
        MiningRules.DigChance(grade, skill).Should().Be(percent);

    [Theory]
    [InlineData(1, 1, 1)]
    [InlineData(20, 10, 10)]
    [InlineData(21, 1, 11)]
    [InlineData(50, 10, 20)]
    [InlineData(51, 5, 25)]
    [InlineData(70, 10, 30)]
    [InlineData(71, 1, 31)]
    [InlineData(85, 10, 40)]
    [InlineData(86, 1, 41)]
    [InlineData(90, 10, 50)]
    [InlineData(94, 3, 53)]
    [InlineData(97, 10, 70)]
    [InlineData(99, 10, 80)]
    [InlineData(100, 10, 90)]
    public void TheAmountOfOre_FollowsTheBandsOfTheTable(int band, int within, int pieces) =>
        MiningRules.OreAmount(band, within).Should().Be(pieces);

    [Fact]
    public void TheBands_CoverTheWholeRollAndTheirSharesAreTheTables()
    {
        var shares = new int[9];
        for (var band = 1; band <= 100; band++) shares[(MiningRules.OreAmount(band, 1) - 1) / 10]++;
        shares.Should().Equal(20, 30, 20, 15, 5, 4, 3, 2, 1);
    }

    [Theory]
    [InlineData(0, 100, true, 1, 0)]
    [InlineData(1, 88, true, 2, 0)]
    [InlineData(1, 89, false, 1, 10_800)] // a failed upgrade takes 10 % of the points: 12000 -> 10800
    [InlineData(8, 34, false, 8, 1_382_400)]
    [InlineData(9, 1, false, 9, 1_536_000)] // the best has no next
    public void AnUpgrade_ByTheRollAndTheChance_TakingTenPercentOnFailure(int grade, int roll, bool succeeded, int next, long points)
    {
        var full = grade < 9 ? MiningRules.PointsToFull[grade] : 1_536_000;
        var result = MiningRules.Upgrade(grade, full, roll, FailedUpgrade.TakeTenPercent);
        (result.Succeeded, result.Grade, result.Points).Should().Be((succeeded, next, points));
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 0)]
    [InlineData(5, 4)]
    public void TheClassicRule_TakesTheFailedPickaxeOneGradeDownWithNoPoints(int grade, int below)
    {
        var result = MiningRules.Upgrade(grade, MiningRules.PointsToFull[grade], 100, FailedUpgrade.OneGradeDown);
        (result.Succeeded, result.Grade, result.Points).Should().Be((grade == 0 ? true : false, grade == 0 ? 1 : below, 0));
    }

    [Theory]
    [InlineData(true, 60)]
    [InlineData(false, 30)]
    public void ASmelting_HasSixtyPercentAtItsSmelterAndThirtyAtAnother(bool itsOwn, int percent) =>
        new MiningFile().SmeltChance(itsOwn).Should().Be(percent);

    [Theory]
    [InlineData(1, 5)]
    [InlineData(5, 5)]
    [InlineData(10, 10)]
    [InlineData(15, 15)]
    [InlineData(99, 15)]
    public void TheStrokes_AreFiveToFifteen(int roll, int strokes) => MiningRules.Strokes(roll).Should().Be(strokes);

    [Fact]
    public void ADigsDraw_StaysInItsRanges_ForEveryCaseOfTheSource()
    {
        foreach (var pick in new Func<int, int, int>[] { (min, _) => min, (_, max) => max - 1, (min, max) => (min + max) / 2 })
        {
            var draw = DigDraw.Make(pick);
            draw.Strokes.Should().BeInRange(5, 15);
            draw.OreRoll.Should().BeInRange(1, 100);
            draw.BandRoll.Should().BeInRange(1, 100);
            draw.WithinRoll.Should().BeInRange(1, 10);
            draw.OffsetX.Should().BeInRange(-200, 200);
            draw.OffsetY.Should().BeInRange(-200, 200);
        }
    }

    private const string Good = """
        { "pickaxes": [ 1, 2, 3, 4, 5, 6, 7, 8, 9, 10 ], "pickaxeNpc": 20, "spiritStones": [ 30 ],
          "ores": [ { "ore": 40, "refined": 41, "price": 3000, "smelter": 20 } ],
          "places": [ { "id": "a", "map": "m", "x": 1, "y": 1, "range": 100, "kinds": [ { "vein": 50, "ore": 40, "weight": 10 } ] } ] }
        """;

    [Fact]
    public void AGoodFile_IsRead_AndKnowsItsPickaxes()
    {
        MiningFile.TryParse(Good, out var file, out var error).Should().BeTrue(error);
        file.GradeOf(1).Should().Be(0);
        file.GradeOf(10).Should().Be(9);
        file.GradeOf(11).Should().Be(-1);
        file.OreOf(40)!.NeedsStone.Should().BeTrue();
    }

    [Theory]
    [InlineData("""{ "pickaxes": [ 1, 2 ] }""")] // neither none nor ten
    [InlineData("""{ "pickaxes": [ 1, 1, 3, 4, 5, 6, 7, 8, 9, 10 ] }""")] // one twice
    [InlineData("""{ "ores": [ { "ore": 40, "refined": 40, "smelter": 1 } ] }""")] // refined as itself
    [InlineData("""{ "ores": [ { "ore": 40, "refined": 41 } ] }""")] // no smelter
    [InlineData("""{ "places": [ { "id": "a", "map": "m", "kinds": [ { "vein": 50, "ore": 40, "weight": 10 } ] } ] }""")] // an ore that is not listed
    [InlineData("""{ "places": [ { "id": "a", "map": "m", "kinds": [] } ] }""")] // no kind
    [InlineData("""{ "places": [ { "id": "a", "map": "m", "everyMinSeconds": 5, "everyMaxSeconds": 1, "kinds": [ { "vein": 50, "ore": 40, "weight": 1 } ] } ] }""")]
    [InlineData("""{ "pickaxes": [ 1, 2, 3, 4, 5, 6, 7, 8, 9, 10 ], "ores": [ { "ore": 5, "refined": 41, "smelter": 1 } ] }""")] // a pickaxe that is an ore too
    [InlineData("""{ "pickaxes": [ 1, 2, 3, 4, 5, 6, 7, 8, 9, 10 ], "spiritStones": [ 10 ] }""")] // a pickaxe that is a stone too
    [InlineData("""{ "spiritStones": [ 41 ], "ores": [ { "ore": 40, "refined": 41, "smelter": 1 } ] }""")] // a refined ore that is a stone too
    [InlineData("""{ "pickaxe": 1 }""")] // a name nobody reads
    [InlineData("not json")]
    public void ABadFile_IsRefused_WithTheLineThatHasTheMistake(string text)
    {
        MiningFile.TryParse(text, out _, out var error).Should().BeFalse();
        error.Should().NotBeEmpty();
    }

    [Theory]
    [InlineData("""{ }""", 60, 30)]
    [InlineData("""{ "ownChance": 100, "otherChance": 0 }""", 100, 0)]
    public void TheChancesOfASmelting_AreTheFiles_Or60And30(string text, int own, int other)
    {
        MiningFile.TryParse(text, out var file, out var error).Should().BeTrue(error);
        (file.SmeltChance(true), file.SmeltChance(false)).Should().Be((own, other));
        MiningFile.TryParse("""{ "ownChance": 101 }""", out _, out _).Should().BeFalse();
    }

    [Theory]
    [InlineData("TakeTenPercent", true)]
    [InlineData("OneGradeDown", true)]
    [InlineData("onegradedown", true)]
    [InlineData("5", false)]
    [InlineData("Nothing", false)]
    public void TheRuleOfAFailedUpgrade_IsOneOfTheTwoNames(string rule, bool valid) =>
        (new MiningOptions { FailedUpgrade = rule }.Problem() is null).Should().Be(valid);

    [Fact]
    public void TheOptions_AreCheckedAtTheirBounds()
    {
        new MiningOptions().Problem().Should().BeNull();
        new MiningOptions { ReachUnits = 50 }.Problem().Should().NotBeNull();
        new MiningOptions { StrokeSeconds = 0 }.Problem().Should().NotBeNull();
        new MiningOptions { MinLevel = 0 }.Problem().Should().NotBeNull();
    }

    [Theory]
    [InlineData(20u, "NPC 20")] // the pickaxe NPC is not a monster of the table
    [InlineData(21u, "NPC 21")] // nor is a smelter
    public void TheStart_RefusesAnNpcThatIsNotInTheMonsterTable(uint missing, string said)
    {
        var items = Substitute.For<IItemManager>();
        items.GetItem(Arg.Any<uint>()).Returns(call => new ItemData { Id = call.Arg<uint>(), Type = (byte)EItemType.PICK });
        var monsters = Substitute.For<IMonsterManager>();
        monsters.GetMonster(Arg.Any<uint>()).Returns(call => call.Arg<uint>() == missing ? null : new MonsterData { Id = call.Arg<uint>(), Type = EEntityType.NPC });
        MiningFile.TryParse("""
            { "pickaxes": [ 1, 2, 3, 4, 5, 6, 7, 8, 9, 10 ], "pickaxeNpc": 20, "ores": [ { "ore": 40, "refined": 41, "smelter": 21 } ] }
            """, out var file, out var error).Should().BeTrue(error);
        var service = new MiningService(NullLogger<MiningService>.Instance, Options.Create(new GameOptions()), Substitute.For<IFileProvider>(), items, new EventSystem());
        service.Set(file);

        var starting = () => service.Validate(Substitute.For<IWorld>(), monsters);

        starting.Should().Throw<FatalLoadException>().WithMessage($"*{said}*");
    }
}
