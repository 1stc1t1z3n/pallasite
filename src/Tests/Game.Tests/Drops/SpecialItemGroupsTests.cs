#pragma warning disable CA5394 // seeded, for a reproducible count
using System.Text;
using AwesomeAssertions;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.Game.Drops;
using Pallasite.Game.Services;
using Xunit;

namespace Game.Tests;

/// <summary>The box groups of the operator's data (S2-68): the file, what is left out, and the chances counted over many openings</summary>
public class SpecialItemGroupsTests
{
    private readonly IItemManager _items = Substitute.For<IItemManager>();

    public SpecialItemGroupsTests()
    {
        _items.GetItem(Arg.Any<uint>()).Returns(call => call.Arg<uint>() switch
        {
            100 or 200 => new ItemData { Id = call.Arg<uint>(), Size = 1 },        // boxes
            101 => new ItemData { Id = 101, Size = 1, Flags = 1 << 2 },             // a stack
            102 => new ItemData { Id = 102, Size = 3 },                             // a big, single piece
            _ => null,
        });
    }

    private async Task<SpecialItemGroups> LoadAsync(string text)
    {
        var file = Substitute.For<IFileInfo>();
        file.Exists.Returns(true);
        file.CreateReadStream().Returns(_ => new MemoryStream(Encoding.UTF8.GetBytes(text)));
        var files = Substitute.For<IFileProvider>();
        files.GetFileInfo(SpecialItemGroups.FileName).Returns(file);
        var groups = new SpecialItemGroups(NullLogger<SpecialItemGroups>.Instance, files,
            new ParserService(NullLoggerFactory.Instance, files), _items);
        await groups.LoadAsync(TestContext.Current.CancellationToken);
        return groups;
    }

    private const string Data = """
        Group Chest
        {
            Vnum    100
            Type    special
            1   101 20  70
            2   102 1   25
            3   1   50000   4
            4   exp 900 1
        }

        Group Bag
        {
            Vnum    200
            Type    pct
            1   101 5   50
            2   102 1   10
            3   999 1   50
            4   101 300 50
            5   101 1   150
        }

        Group NoBox
        {
            Vnum    777
            Type    special
            1   101 1   1
        }

        Group NoType
        {
            Vnum    100
            1   101 1   1
        }
        """;

    [Fact]
    public async Task TheFile_GivesTheGroupsThatCanWork_AndLeavesOutTheLinesThatCannot()
    {
        var groups = await LoadAsync(Data);

        groups.Count.Should().Be(2, "a box that does not exist, and a group with no Type, are left out");
        var chest = groups.Get(100)!;
        chest.Rule.Should().Be(BoxRule.Special);
        chest.Entries.Should().Equal(
            new BoxEntry(BoxKind.Item, 101, 20, 70), new BoxEntry(BoxKind.Item, 102, 1, 25),
            new BoxEntry(BoxKind.Yang, 0, 50000, 4), new BoxEntry(BoxKind.Experience, 0, 900, 1));
        var bag = groups.Get(200)!;
        bag.Rule.Should().Be(BoxRule.Pct);
        bag.Entries.Should().Equal(new BoxEntry(BoxKind.Item, 101, 5, 50), new BoxEntry(BoxKind.Item, 102, 1, 10));
        // left out: an item that does not exist, more than one stack (300), a chance above 100 percent
    }

    [Theory]
    [InlineData("1.67", 16_700L)]
    [InlineData("0.0001", 1L)]
    [InlineData("12.5", 125_000L)]
    [InlineData("100", 1_000_000L)]
    [InlineData("100.0", 1_000_000L)]
    [InlineData("7", 70_000L)]
    public async Task APctChance_TakesWholeNumbersAndDecimals_ExactInside(string written, long scaled)
    {
        var groups = await LoadAsync($"Group G\n{{\nVnum 200\nType pct\n1 101 1 {written}\n}}\n");

        groups.Get(200)!.Entries.Single().Chance.Should().Be(scaled);
    }

    [Theory]
    [InlineData("1,67")]
    [InlineData("1.67891")]
    [InlineData("1.")]
    [InlineData(".5")]
    [InlineData("0")]
    [InlineData("0.0")]
    [InlineData("100.01")]
    [InlineData("1e2")]
    [InlineData("-1")]
    public async Task APctChance_ThatIsNotAGoodNumber_LeavesTheLineOut(string written)
    {
        var groups = await LoadAsync($"Group G\n{{\nVnum 200\nType pct\n1 101 1 {written}\n2 101 2 50\n}}\n");

        groups.Get(200)!.Entries.Select(e => e.Count).Should().Equal(2u);
    }

    [Fact]
    public async Task AWeightOfASpecialBox_CanHaveDecimalsToo()
    {
        var groups = await LoadAsync("Group G\n{\nVnum 100\nType special\n1 101 1 0.5\n2 102 1 1.5\n}\n");

        groups.Get(100)!.Entries.Select(e => e.Chance).Should().Equal(5_000L, 15_000L);
    }

    [Fact]
    public async Task AChanceOfOneInSixty_IsGivenAboutOneInSixty()
    {
        var group = (await LoadAsync("Group G\n{\nVnum 200\nType pct\n1 101 1 1.67\n}\n")).Get(200)!;
        var random = new Random(7);

        var given = Enumerable.Range(0, 300_000).Count(_ => group.Roll(random).Count == 1);

        given.Should().BeInRange(4_700, 5_300, "1.67 percent of 300,000 is 5,010");
    }

    [Fact]
    public async Task TheBiggest_IsTheLargestPiece_OfASpecialBox_AndEveryPiece_OfAPctOne()
    {
        var groups = await LoadAsync(Data);
        int Cells(uint vnum) => vnum == 102 ? 3 : 1;

        groups.Get(100)!.BiggestItems(Cells).Select(e => e.Vnum).Should().Equal(102);
        groups.Get(200)!.BiggestItems(Cells).Select(e => e.Vnum).Should().Equal(101, 102);
        groups.Get(100)!.BiggestYang().Should().Be(50000);
    }

    [Fact]
    public async Task ASpecialBox_GivesExactlyOneLine_AndTheChancesAreTheWeights_OverManyOpenings()
    {
        var chest = (await LoadAsync(Data)).Get(100)!;
        var random = new Random(68);
        var seen = new Dictionary<BoxKind, int>();
        var items = new Dictionary<uint, int>();
        const int N = 200_000;

        for (var i = 0; i < N; i++)
        {
            var rolled = chest.Roll(random);
            rolled.Should().ContainSingle();
            seen[rolled[0].Kind] = seen.GetValueOrDefault(rolled[0].Kind) + 1;
            if (rolled[0].Kind == BoxKind.Item) items[rolled[0].Vnum] = items.GetValueOrDefault(rolled[0].Vnum) + 1;
        }

        // weights 70, 25, 4, 1 of 100
        Share(items[101], N).Should().BeApproximately(0.70, 0.005);
        Share(items[102], N).Should().BeApproximately(0.25, 0.005);
        Share(seen[BoxKind.Yang], N).Should().BeApproximately(0.04, 0.003);
        Share(seen[BoxKind.Experience], N).Should().BeApproximately(0.01, 0.002);
    }

    [Fact]
    public async Task APctBox_RollsEveryLineOnItsOwnPercent_OverManyOpenings()
    {
        var bag = (await LoadAsync(Data)).Get(200)!;
        var random = new Random(69);
        var counts = new int[2];
        const int N = 200_000;

        for (var i = 0; i < N; i++)
        {
            foreach (var r in bag.Roll(random)) counts[r.Vnum == 101 ? 0 : 1]++;
        }

        Share(counts[0], N).Should().BeApproximately(0.50, 0.005);
        Share(counts[1], N).Should().BeApproximately(0.10, 0.003);
    }

    [Fact]
    public async Task ABoxWithAChanceOf100_AlwaysGivesIt()
    {
        var group = new BoxGroup(100, BoxRule.Pct, [new BoxEntry(BoxKind.Item, 101, 1, 100)]);
        var random = new Random(70);

        for (var i = 0; i < 10_000; i++) group.Roll(random).Should().ContainSingle();
        (await LoadAsync("")).Count.Should().Be(0);
    }

    private static double Share(int count, int of) => (double)count / of;
}
