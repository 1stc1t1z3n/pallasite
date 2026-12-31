using AwesomeAssertions;
using Pallasite.API.Core.Models;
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
    public void AFileThatNamesNoShare_GivesAQuarterAfterTheLimit_AndOneThatNamesItsOwnKeepsIt()
    {
        var none = DungeonFile.Parse("cave.json", Head + Phase + "\"prize\": { \"perDay\": 1, \"experience\": 1000 } }").Prize!;
        var own = DungeonFile.Parse("cave.json", Head + Phase + "\"prize\": { \"perDay\": 1, \"experience\": 1000, \"experienceOverLimitPercent\": 100 } }").Prize!;

        none.OverLimitExperience.Should().Be(250u);
        own.OverLimitExperience.Should().Be(1000u);
    }

    [Fact]
    public void AGoodPrize_IsRead()
    {
        var file = DungeonFile.Parse("cave.json", Head + Phase + "\"prize\": { \"perDay\": 2, \"experience\": 500000, \"items\": [ { \"item\": 7, \"count\": 1, \"oneIn\": 6 } ], \"yang\": 60000 } }");

        file.Prize.Should().BeEquivalentTo(new DungeonPrize(2, 500000, [new PrizeItem(7, 1, 6)], 60000));
        DungeonFile.Parse("cave.json", Head + "\"deaths\": 0 }").Prize.Should().BeNull("a dungeon with no prize");
    }

    [Theory]
    [InlineData(1000u, 100, 1000u)]
    [InlineData(1000u, 50, 500u)]
    [InlineData(1000u, 0, 0u)]
    [InlineData(1u, 50, 0u)]
    public void AWinAfterTheLimitOfTheDay_GivesTheShareOfTheExperienceTheFileSays(uint experience, int percent, uint expected) =>
        new DungeonPrize(1, experience, null, 10, percent).OverLimitExperience.Should().Be(expected);

    [Fact]
    public void AShareOfMoreThanAllTheExperience_StopsTheStart()
    {
        var parse = () => DungeonFile.Parse("cave.json", Head + Phase + "\"prize\": { \"perDay\": 1, \"experience\": 10, \"experienceOverLimitPercent\": 101 } }");
        parse.Should().Throw<FatalLoadException>().Which.Message.Should().Contain("experienceOverLimitPercent");
    }

    [Fact]
    public void AnOwedWin_IsAskedEverySecond_UntilTheTriesOfItsClaimAreUsed_ThenOnceAMinute()
    {
        var owed = new DungeonManager.Owed(null!, 1, default);

        owed.Retry(3).Should().Be(TimeSpan.FromSeconds(1));
        owed.Failures = 2;
        owed.Retry(3).Should().Be(TimeSpan.FromSeconds(1), "one try is left");
        owed.Failures = 3;
        owed.Retry(3).Should().Be(TimeSpan.FromSeconds(60), "the server stops asking every second");
    }

    [Fact]
    public void APrizeWithNoPhases_StopsTheStart()
    {
        var parse = () => DungeonFile.Parse("cave.json", Head + "\"prize\": { \"perDay\": 1, \"yang\": 10 } }");
        parse.Should().Throw<FatalLoadException>().Which.Message.Should().Contain("phases");
    }

    private const string Phase = "\"phases\": [ { \"at\": { \"x\": 500, \"y\": 500 }, \"spawn\": [ { \"monster\": 42, \"x\": 500, \"y\": 500 } ], \"until\": { \"killed\": \"all\" } } ], ";

    private sealed class Model(int perDay)
    {
        public QuestStateData Db { get; private set; } = new(PrizeBook.QuestId, "", []);
        public QuestState Live { get; private set; } = new(PrizeBook.QuestId);
        public int Counted { get; private set; }
        public int Given { get; private set; }

        public void Crash()
        {
            Live = new QuestState(PrizeBook.QuestId);
            Live.Load(Db.State, Db.Flags);
        }

        // the unit of a win: all of it or nothing
        public void Win(int today, int seed, bool databaseAccepts)
        {
            if (!PrizeBook.CanCount(Live)) return;
            var count = PrizeBook.CountOn(Live, "cave", today);
            if (count >= perDay) return; // the experience alone
            Live.SetName(PrizeBook.DueState("cave"));
            PrizeBook.Owe(Live, "cave", today, count + 1, seed);
            Commit(databaseAccepts, () => Counted++);
        }

        public void Claim(bool bagHasRoom, bool databaseAccepts)
        {
            if (PrizeBook.Due(Live) is null || !bagHasRoom) return;
            Live.SetName(PrizeBook.Free);
            PrizeBook.Settle(Live);
            Commit(databaseAccepts, () => Given++);
        }

        private void Commit(bool accepted, Action done)
        {
            if (!accepted)
            {
                Crash(); // refused: the session ends and the next one has what the database has
                return;
            }

            Db = Live.ToData();
            done();
        }
    }

    [Fact]
    public void AnyOrderOfWinClaimFullBagRefusalRelogAndCrash_GivesWhatWasCounted_OrOneIsWaiting_NeverTwo()
    {
        for (var seed = 0; seed < 300; seed++)
        {
#pragma warning disable CA5394 // a seeded dice of a test
            var dice = new Random(seed);
            var model = new Model(perDay: 2);
            var today = 1000;
            var drawn = new Dictionary<int, IReadOnlyList<PrizeItem>>();
            var prize = new DungeonPrize(2, 1, [new PrizeItem(7, 1, 2), new PrizeItem(8, 1, 3)]);
            for (var step = 0; step < 200; step++)
            {
                switch (dice.Next(6))
                {
                    case 0: model.Win(today, dice.Next(1, int.MaxValue), dice.Next(4) != 0); break;
                    case 1: model.Claim(dice.Next(3) != 0, dice.Next(4) != 0); break;
                    case 2: model.Crash(); break;
                    case 3: if (dice.Next(4) == 0) today++; break;
                    default: model.Win(today, dice.Next(1, int.MaxValue), true); break;
                }

                var waiting = PrizeBook.Due(model.Live) is null ? 0 : 1;
                (model.Counted - model.Given).Should().Be(waiting, $"seed {seed} step {step}: prizes given plus the one waiting are the prizes counted");
                if (waiting == 1)
                {
                    // the same draw every time it is asked, whatever happened in between
                    var items = prize.Draw(PrizeBook.SeedOf(model.Live));
                    if (!drawn.TryAdd(PrizeBook.SeedOf(model.Live), items)) drawn[PrizeBook.SeedOf(model.Live)].Should().BeEquivalentTo(items);
                }
            }
#pragma warning restore CA5394
        }
    }

    [Fact]
    public void TheThirdWinOfTheDay_IsNotCounted_AndTheNextDayStartsAgain()
    {
        var model = new Model(perDay: 2);
        foreach (var _ in new[] { 1, 2 })
        {
            model.Win(500, 11, true);
            model.Claim(true, true);
        }

        model.Counted.Should().Be(2);
        model.Win(500, 12, true);
        model.Counted.Should().Be(2, "past the limit of the day");
        PrizeBook.Due(model.Live).Should().BeNull();
        PrizeBook.CountOn(model.Live, "cave", 500).Should().Be(2);

        model.Win(501, 13, true);
        model.Counted.Should().Be(3, "a new day");
        PrizeBook.CountOn(model.Live, "cave", 501).Should().Be(1);
    }

    [Fact]
    public void AWaitingPrize_BlocksACountedWin_AndAFullBagKeepsTheSameDraw()
    {
        var model = new Model(perDay: 5);
        model.Win(500, 777, true);
        var seed = PrizeBook.SeedOf(model.Live);
        model.Win(500, 888, true);
        model.Counted.Should().Be(1, "one prize waits: a second is not counted over it");
        model.Claim(false, true);
        PrizeBook.Due(model.Live).Should().Be("cave");
        PrizeBook.SeedOf(model.Live).Should().Be(seed, "a full bag keeps the draw");
        model.Crash();
        PrizeBook.SeedOf(model.Live).Should().Be(seed, "a stop keeps it too");
        model.Claim(true, true);
        model.Given.Should().Be(1);
        PrizeBook.SeedOf(model.Live).Should().Be(0, "given: the draw goes");
    }

    private const string Head = """
        { "id": "cave", "map": "test_map",
          "entry": { "npc": 9000, "minLevel": 5, "maxLevel": 50, "minPlayers": 1, "maxPlayers": 4, "x": 500, "y": 500 },
          "exit": { "map": "test_map", "x": 600, "y": 600 },
          "timeLimitSeconds": 600,
        """;
}
