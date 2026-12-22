using AwesomeAssertions;
using Pallasite.Game;
using Pallasite.Game.Dungeons;

namespace Game.Tests;

/// <summary>DG-07, the parts that need no player: the day of the prizes, the draw from a seed and the block of the file</summary>
public sealed class DungeonPrizeTests
{
    private static readonly TimeZoneInfo Lisbon = TimeZoneInfo.FindSystemTimeZoneById("Europe/Lisbon");
    private static readonly TimeOnly Six = new(6, 0);

    private static int Day(string utc) => DungeonDay.Of(DateTimeOffset.Parse(utc, System.Globalization.CultureInfo.InvariantCulture), Lisbon, Six);

    [Fact]
    public void ADayChangesAtSixInLisbon_AlsoWhenTheClockChanges()
    {
        // winter (UTC+0)
        Day("2027-01-10T05:59:00Z").Should().Be(Day("2027-01-09T06:00:00Z"));
        Day("2027-01-10T06:00:00Z").Should().Be(Day("2027-01-10T05:59:00Z") + 1);
        // summer (UTC+1): 06:00 in Lisbon is 05:00 UTC
        Day("2027-07-10T04:59:00Z").Should().Be(Day("2027-07-10T04:00:00Z"));
        Day("2027-07-10T05:00:00Z").Should().Be(Day("2027-07-10T04:59:00Z") + 1);
        // the night the clock goes forward (2027-03-28 01:00 UTC) and back (2027-10-31 01:00 UTC): still two days around 06:00
        Day("2027-03-28T04:59:00Z").Should().Be(Day("2027-03-27T20:00:00Z"));
        Day("2027-03-28T05:00:00Z").Should().Be(Day("2027-03-28T04:59:00Z") + 1);
        Day("2027-10-31T05:59:00Z").Should().Be(Day("2027-10-30T20:00:00Z"));
        Day("2027-10-31T06:00:00Z").Should().Be(Day("2027-10-31T05:59:00Z") + 1);
    }

    [Fact]
    public void ADayIsOneMoreThanTheDayBefore_InAYearOfDays()
    {
        var at = DateTimeOffset.Parse("2027-01-01T12:00:00Z", System.Globalization.CultureInfo.InvariantCulture);
        for (var i = 0; i < 400; i++)
            (DungeonDay.Of(at.AddDays(i + 1), Lisbon, Six) - DungeonDay.Of(at.AddDays(i), Lisbon, Six)).Should().Be(1);
    }

    [Theory]
    [InlineData("06:00", true)]
    [InlineData("23:59", true)]
    [InlineData("6:00", false)]
    [InlineData("24:00", false)]
    [InlineData("", false)]
    public void TheStartOfTheDay_IsHHmm(string text, bool good) => DungeonDay.TryParseStart(text, out _).Should().Be(good);

    private static DungeonPrize Prize(params PrizeItem[] items) => new(2, 500, items, 60_000);

    [Fact]
    public void TheSameSeed_DrawsTheSameItems_AndASureItemIsAlwaysThere()
    {
        var prize = Prize(new PrizeItem(100, 1, 1), new PrizeItem(200, 1, 6), new PrizeItem(300, 3, 2));

        for (var seed = -5; seed < 50; seed++)
        {
            prize.Draw(seed).Should().Equal(prize.Draw(seed));
            prize.Draw(seed).Should().Contain(new PrizeItem(100, 1, 1));
        }
    }

    [Fact]
    public void AnItemOneInSix_ComesOutAboutOneTimeInSix_AndDifferentItemsDoNotMoveTogether()
    {
        var prize = Prize(new PrizeItem(200, 1, 6), new PrizeItem(201, 1, 6));
        var (a, b, both) = (0, 0, 0);
        for (var seed = 0; seed < 6000; seed++)
        {
            var drawn = prize.Draw(seed);
            var (hasA, hasB) = (drawn.Any(i => i.Item == 200), drawn.Any(i => i.Item == 201));
            if (hasA) a++;
            if (hasB) b++;
            if (hasA && hasB) both++;
        }

        a.Should().BeInRange(800, 1200);
        b.Should().BeInRange(800, 1200);
        both.Should().BeInRange(80, 220, "independent: about 1 in 36");
    }

    [Theory]
    [InlineData("\"perDay\": 0, \"experience\": 5", "perDay")]
    [InlineData("\"perDay\": 11, \"experience\": 5", "perDay")]
    [InlineData("\"perDay\": 1", "gives nothing")]
    [InlineData("\"perDay\": 1, \"items\": [ { \"item\": 0 } ]", "items[0].item")]
    [InlineData("\"perDay\": 1, \"items\": [ { \"item\": 5, \"count\": 0 } ]", "count")]
    [InlineData("\"perDay\": 1, \"items\": [ { \"item\": 5, \"oneIn\": 0 } ]", "oneIn")]
    public void ABadPrize_StopsTheStart_AndSaysWhy(string prize, string why)
    {
        var act = () => DungeonFile.Parse("cave.json", Head + $"\"prize\": {{ {prize} }} }}");

        act.Should().Throw<FatalLoadException>().Which.Message.Should().Contain("dungeons/cave.json").And.Contain(why);
    }

    [Fact]
    public void AGoodPrize_IsRead()
    {
        var file = DungeonFile.Parse("cave.json", Head + "\"prize\": { \"perDay\": 2, \"experience\": 500000, \"items\": [ { \"item\": 7, \"count\": 1, \"oneIn\": 6 } ], \"yang\": 60000 } }");

        file.Prize.Should().BeEquivalentTo(new DungeonPrize(2, 500000, [new PrizeItem(7, 1, 6)], 60000));
        DungeonFile.Parse("cave.json", Head + "\"timeLimitSeconds\": 600 }").Prize.Should().BeNull("a dungeon with no prize");
    }

    private const string Head = """
        { "id": "cave", "map": "test_map",
          "entry": { "npc": 9000, "minLevel": 5, "maxLevel": 50, "minPlayers": 1, "maxPlayers": 4, "x": 500, "y": 500 },
          "exit": { "map": "test_map", "x": 600, "y": 600 },
          "timeLimitSeconds": 600,
        """;
}
