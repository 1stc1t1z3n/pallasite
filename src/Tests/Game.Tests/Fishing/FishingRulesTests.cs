using AwesomeAssertions;
using Pallasite.Game.Fishing;
using Xunit;

namespace Game.Tests;

/// <summary>The numbers of fishing (docs/design/items/fishing.md): pure tables, a fixed pull time and fixed draws</summary>
public class FishingRulesTests
{
    private static TimeSpan Steps(int n) => TimeSpan.FromMilliseconds(n * 200);

    [Theory]
    [InlineData(15, 80)] // 3.0 s: the best moment of a normal fish
    [InlineData(14, 50)]
    [InlineData(16, 50)]
    [InlineData(13, 30)]
    [InlineData(18, 25)]
    [InlineData(10, 20)] // 1 s away
    [InlineData(6, 4)] // a little under 2 s away
    [InlineData(5, 0)] // 2 s away: out
    [InlineData(0, 0)]
    public void ANormalFish_HasTheChanceOfItsDistanceFromTheBestMomentAsync(int step, int expected) =>
        FishingRules.TimeChance(Timing.Normal, Steps(step)).Should().Be(expected);

    [Fact]
    public void TheMomentIsRoundedToTheNearestStep() =>
        FishingRules.TimeChance(Timing.Normal, TimeSpan.FromMilliseconds(3090)).Should().Be(80, "3.09 s is step 15");

    [Fact]
    public void ASlowFish_IsBestAt5Seconds_AndAQuickOneAt1() =>
        (FishingRules.TimeChance(Timing.Slow, Steps(25)), FishingRules.TimeChance(Timing.Quick, Steps(5)), FishingRules.TimeChance(Timing.Slow, Steps(20)))
            .Should().Be((80, 80, 20), "a slow fish at 4 s is 5 steps from its best");

    [Fact]
    public void AnEasyFish_HasTwentyMore_AtMost100_AndAlwaysAtLeast20() =>
        (FishingRules.TimeChance(Timing.Easy, Steps(15)), FishingRules.TimeChance(Timing.Easy, Steps(14)), FishingRules.TimeChance(Timing.Easy, Steps(0)))
            .Should().Be((100, 70, 20));

    [Fact]
    public void AnAlwaysFish_IsHundredAtAnyMoment() =>
        FishingRules.TimeChance(Timing.Always, Steps(0)).Should().Be(100);

    [Fact]
    public void TheDrawMovesTheBestMoment_ByItsSteps()
    {
        FishingRules.TimeChance(Timing.Normal, Steps(17), shiftSteps: 2).Should().Be(80);
        FishingRules.TimeChance(Timing.Normal, Steps(15), shiftSteps: 2).Should().Be(30);
        FishingRules.TimeChance(Timing.Normal, Steps(13), shiftSteps: -2).Should().Be(80);
    }

    [Theory]
    [InlineData(130, 257, 50)] // rod +10 (100) with a worm (20) and a bait of 10: 130 of 257 (the whole number, rounded down)
    [InlineData(120, 257, 46)]
    [InlineData(500, 257, 100)]
    [InlineData(0, 10, 0)]
    public void TheStrengthChance_IsRodPlusBaitOverTheDifficulty_AtMost100(int strength, int difficulty, int expected) =>
        FishingRules.StrengthChance(strength, difficulty).Should().Be(expected);

    [Theory]
    [InlineData(1, 10, 5, 100)]
    [InlineData(2, 20, 10, 88)]
    [InlineData(3, 40, 20, 77)]
    [InlineData(4, 80, 40, 66)]
    [InlineData(5, 120, 60, 55)]
    [InlineData(6, 140, 70, 44)]
    [InlineData(7, 160, 80, 33)]
    [InlineData(19, 400, 200, 33)]
    [InlineData(20, 420, 210, 33)]
    public void TheRods_TrainAndUpgradeByTheirNumber(int number, int points, int oneIn, int upgrade)
    {
        FishingRules.RodStrength(number).Should().Be(10 * number);
        FishingRules.PointsNeeded(number).Should().Be(points);
        FishingRules.TrainOneIn(number).Should().Be(oneIn);
        FishingRules.UpgradeChance(number).Should().Be(upgrade);
    }

    [Fact]
    public void AFailedUpgrade_LeavesTheRodBelow_AndNeverUnderTheFirst() =>
        (FishingRules.FailedUpgradeRod(1), FishingRules.FailedUpgradeRod(2), FishingRules.FailedUpgradeRod(9)).Should().Be((1, 1, 8));

    private static FishingPlace Place() => new()
    {
        Id = "p", Maps = ["m"], Nothing = 3,
        Fish = [new PlaceFish { Fish = "a", Weight = 5 }, new PlaceFish { Fish = "b", Weight = 2 }],
    };

    [Theory]
    [InlineData(0, null)]
    [InlineData(2, null)]
    [InlineData(3, "a")]
    [InlineData(7, "a")]
    [InlineData(8, "b")]
    [InlineData(9, "b")]
    public void TheWeightedDraw_FallsOnNothing_OrAFish_ByItsRoll(int roll, string? fish)
    {
        var place = Place();
        FishingRules.TotalWeight(place).Should().Be(10);
        FishingRules.Pick(place, roll)?.Fish.Should().Be(fish);
        if (fish is null) FishingRules.Pick(place, roll).Should().BeNull();
    }

    [Fact]
    public void TheLengthOfALiveFish_IsBetweenItsLimits_AndOnlyRarelyAboveThem()
    {
        var length = new FishLength { Min = 100, Max = 200, Record = 300 };
        var random = new Random(3);
        var draws = Enumerable.Range(0, 2000).Select(_ => FishingRules.DrawLength(length, random)).ToList();
        draws.Should().OnlyContain(x => x >= 100 && x <= 300);
        draws.Count(x => x > 200).Should().BeInRange(1, 60, "about one in a hundred is above the usual largest");
    }

    [Fact]
    public void ACastDraw_FollowsFromItsSeed_AndStaysInsideTheOptions()
    {
        var options = new FishingOptions { BiteMinSeconds = 10, BiteMaxSeconds = 40, BestMomentJitterSteps = 2 };
        var first = CastDraw.Make(new Random(42), options, 10);
        CastDraw.Make(new Random(42), options, 10).Should().Be(first);
        for (var seed = 0; seed < 200; seed++)
        {
            var d = CastDraw.Make(new Random(seed), options, 10);
            d.BiteAfter.TotalSeconds.Should().BeInRange(10, 40);
            d.Shift.Should().BeInRange(-2, 2);
            d.FishRoll.Should().BeInRange(0, 9);
        }
    }

    [Fact]
    public void TheDefaultOptions_AreValid_AndTheBadOnesAreNot()
    {
        new FishingOptions().IsValid.Should().BeTrue();
        new FishingOptions { BiteMinSeconds = 20, BiteMaxSeconds = 10 }.IsValid.Should().BeFalse();
        new FishingOptions { PullWindowSeconds = 0 }.IsValid.Should().BeFalse();
        new FishingOptions { NearMeters = 9, ReachMeters = 8 }.IsValid.Should().BeFalse();
    }

    private const string Good = """
        { "fisherman": 20000, "rods": [ 27401, 27402 ], "baits": [ { "item": 27410, "strength": 10 } ],
          "fish": [ { "id": "perch", "item": 27420, "difficulty": 40, "timing": "normal", "length": { "min": 100, "max": 300, "record": 400 } } ],
          "places": [ { "id": "pond", "maps": [ "map_a" ], "nothing": 3, "fish": [ { "fish": "perch", "weight": 7 } ] } ] }
        """;

    [Theory]
    [InlineData(false, 0, "usual")]
    [InlineData(true, 0, "better")]
    [InlineData(false, 4, null)]
    [InlineData(true, 4, "better")]
    public void ThePlaceWithABook_DrawsFromItsSecondList_ElseTheUsualOne(bool book, int roll, string? fish)
    {
        var place = new FishingPlace
        {
            Id = "p", Nothing = 4,
            Fish = [new PlaceFish { Fish = "usual", Weight = 4 }],
            FishWithBook = [new PlaceFish { Fish = "better", Weight = 6 }],
        };
        FishingRules.TotalWeight(place, book).Should().Be(book ? 10 : 8);
        FishingRules.Pick(place, roll + (book ? 0 : 4), book)?.Fish.Should().Be(fish);
    }

    [Fact]
    public void TheMarbleCampfireAndGrillRows_AreReadAndFound()
    {
        var text = Good.Replace("\"rods\"", "\"marbles\": [ { \"item\": 27430 } ], \"campfireItem\": 27450, \"grill\": [ { \"from\": 27420, \"to\": 27421 } ], \"rods\"");
        FishingFile.TryParse(text, out var file, out var error).Should().BeTrue(error);
        file.MarbleOf(27430)!.Minutes.Should().Be(20, "the default");
        file.GrillOf(27420)!.To.Should().Be(27421);
        file.CampfireItem.Should().Be(27450u);
    }

    [Fact]
    public void TheFile_IsReadAndFound_ByMapAndItem()
    {
        FishingFile.TryParse(Good, out var file, out var error).Should().BeTrue(error);
        file.RodNumber(27402).Should().Be(2);
        file.RodNumber(1).Should().Be(0);
        file.PlaceOf("MAP_A")!.Id.Should().Be("pond");
        file.PlaceOf("map_b").Should().BeNull();
        file.BaitOf(27410)!.Strength.Should().Be(10);
    }

    [Theory]
    [InlineData("{ \"rods\": [ 1, 1 ] }")]
    [InlineData("{ \"baits\": [ { \"item\": 5, \"strength\": 0 } ] }")]
    [InlineData("{ \"fish\": [ { \"id\": \"a\", \"item\": 5, \"difficulty\": 0 } ] }")]
    [InlineData("{ \"fish\": [ { \"id\": \"a\", \"item\": 5, \"difficulty\": 5, \"length\": { \"min\": 9, \"max\": 3, \"record\": 9 } } ] }")]
    [InlineData("{ \"places\": [ { \"id\": \"p\", \"maps\": [ \"m\" ], \"nothing\": 1, \"fish\": [ { \"fish\": \"ghost\", \"weight\": 1 } ] } ] }")]
    [InlineData("{ \"places\": [ { \"id\": \"p\", \"maps\": [ ], \"nothing\": 1 } ] }")]
    [InlineData("{ \"places\": [ { \"id\": \"p\", \"maps\": [ \"m\" ], \"nothing\": 0 } ] }")]
    [InlineData("{ \"unknown\": 1 }")]
    [InlineData("not json")]
    public void AMistakeInTheFile_IsRefusedAtTheStart(string text) =>
        FishingFile.TryParse(text, out _, out var error).Should().BeFalse(error);

    [Fact]
    public void AFileThatStillHasTheOldBooksList_IsToldWhereTheBookWentAtTheStart()
    {
        FishingFile.TryParse("{ \"books\": [ 27440 ] }", out _, out var error).Should().BeFalse();
        error.Should().Contain("books").And.Contain("FishingBook");
    }

    [Fact]
    public void ATwiceListedMap_IsRefused()
    {
        var text = Good.Replace("\"places\": [", "\"places\": [ { \"id\": \"other\", \"maps\": [ \"map_a\" ], \"nothing\": 1 },");
        FishingFile.TryParse(text, out _, out var error).Should().BeFalse();
        error.Should().Contain("map_a");
    }
}
