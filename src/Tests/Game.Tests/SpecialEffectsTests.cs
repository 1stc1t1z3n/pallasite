using AwesomeAssertions;
using Game.Tests.Extensions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Items;
using Pallasite.Extensions;
using Pallasite.Game;
using Pallasite.Game.Extensions;
using Xunit;

namespace Game.Tests;

/// <summary>The effects of the special items: the closed list, the sum of what two worn items give, the checks at the start, the end of a real-time item set when it is made</summary>
public sealed class SpecialEffectsTests
{
    /// <summary>Each bonus on the result of the last: 50 and 20 make 1.8, not 1.7; one bonus alone; none leaves the number as it is</summary>
    [Theory]
    [InlineData(new int[0], 1000, 1000)]
    [InlineData(new[] { 50 }, 1000, 1500)]
    [InlineData(new[] { 20 }, 1000, 1200)]
    [InlineData(new[] { 50, 20 }, 1000, 1800)]
    [InlineData(new[] { 20, 50 }, 1000, 1800)]
    [InlineData(new[] { 50, 20 }, 7, 12)] // 7 x 1.8 = 12.6, cut
    public void TheExperienceBonuses_AreEachOnTheResultOfTheLast(int[] percents, long exp, long expected)
    {
        ArgumentNullException.ThrowIfNull(percents);
        var gains = default(SpecialGains);
        foreach (var percent in percents) gains = gains.With(SpecialItemEffect.Experience, percent);

        gains.Experience(exp).Should().Be(expected);
    }

    [Fact]
    public void EachEffect_SetsItsOwnGain_AndNothingElse()
    {
        default(SpecialGains).With(SpecialItemEffect.DropChance, 0).Should().Be(default(SpecialGains) with { DropChance = true });
        default(SpecialGains).With(SpecialItemEffect.YangChance, 0).Should().Be(default(SpecialGains) with { YangChance = true });
        default(SpecialGains).With(SpecialItemEffect.ThirdHand, 0).Should().Be(default(SpecialGains) with { ThirdHand = true });
        default(SpecialGains).With(SpecialItemEffect.RankByTime, 0).Should().Be(default(SpecialGains) with { RankByTime = true });
        default(SpecialGains).With(SpecialItemEffect.RankByKill, 0).Should().Be(default(SpecialGains) with { RankByKill = true });
        default(SpecialGains).With(SpecialItemEffect.LeaderBook, 30).Should().Be(default(SpecialGains) with { LeaderBook = 30 });
        default(SpecialGains).With(SpecialItemEffect.MoveSpeed, 30).Should().Be(default(SpecialGains) with { MoveSpeed = 30 });
        default(SpecialGains).With(SpecialItemEffect.None, 0).Should().Be(default(SpecialGains));
    }

    /// <summary>The same two gloves worn once and "twice" (from the gloves and from the status) is a bool: the second adds nothing</summary>
    [Fact]
    public void TwoDoublingItems_AreStillOneDoubling() =>
        default(SpecialGains).With(SpecialItemEffect.DropChance, 0).With(SpecialItemEffect.DropChance, 0).DropChance.Should().BeTrue();

    private static SpecialItemsOptions Kinds(params SpecialKind[] kinds) => new() { Kinds = kinds };

    private static SpecialKind Kind(string name, string effect = "", int percent = 0, params uint[] items) =>
        new() { Name = name, Effect = effect, Percent = percent, Items = items };

    [Fact]
    public void TheOriginalKinds_AreUsedWhenTheListIsEmpty_AndFindTheThreeItems()
    {
        var options = new SpecialItemsOptions();
        options.Problem().Should().BeNull();
        options.Find(70050)!.Value.Effect.Should().Be(SpecialItemEffect.RankByTime);
        options.Find(70051)!.Value.Effect.Should().Be(SpecialItemEffect.RankByKill);
        options.Find(70043)!.Value.Effect.Should().Be(SpecialItemEffect.DropChance);
        options.Find(1).Should().BeNull();
    }

    [Fact]
    public void AListOfTheOperator_ReplacesTheOriginalOnes()
    {
        var options = Kinds(Kind("coin", "YangChance", 0, 71004));
        options.Find(71004)!.Value.Effect.Should().Be(SpecialItemEffect.YangChance);
        options.Find(70050).Should().BeNull();
    }

    /// <summary>A bad entry says which entry and what: an unknown effect, an item in two kinds, a percent where there is none or none where it is needed</summary>
    [Theory]
    [InlineData("Experience", 0, "needs a Percent from 1 to 1000")]
    [InlineData("Experience", 1001, "needs a Percent from 1 to 1000")]
    [InlineData("LeaderBook", 101, "needs a Percent from 1 to 100")]
    [InlineData("MoveSpeed", 0, "needs a Percent from 1 to 100")]
    [InlineData("ThirdHand", 5, "has no Percent")]
    [InlineData("Flying", 0, "the effect 'Flying' is not known")]
    [InlineData("None", 0, "is not known")]
    public void ABadEntry_IsRefused_WithTheEntryAndTheReason(string effect, int percent, string text)
    {
        var problem = Kinds(Kind("bad-entry", effect, percent, 1)).Problem();
        problem.Should().Contain("'bad-entry'").And.Contain(text);
    }

    [Fact]
    public void AnItemInTwoKinds_AnEmptyKind_AndAnEqualName_AreRefused()
    {
        Kinds(Kind("a", "", 0, 5), Kind("b", "", 0, 5)).Problem().Should().Contain("item 5 is in two kinds ('a' and 'b')");
        Kinds(Kind("a", "", 0, 5), Kind("A", "", 0, 6)).Problem().Should().Contain("used twice");
        Kinds(Kind("a")).Problem().Should().Contain("'a'").And.Contain("Items");
        Kinds(Kind("a", "", 0, 0)).Problem().Should().Contain("none 0");
        Kinds(Kind(" ", "", 0, 1)).Problem().Should().Contain("Name");
    }

    [Fact]
    public void AFullExample_IsValid_AndTheEffectNamesAreNotCaseSensitive()
    {
        var options = Kinds(
            Kind("rank-by-time", "RankByTime", 0, 70050), Kind("rank-by-kill", "RankByKill", 0, 70051), Kind("double-items", "DropChance", 0, 70043),
            Kind("experience-ring", "Experience", 50, 71001, 71002), Kind("diligence-medal", "experience", 20, 71003),
            Kind("lucky-coin", "YangChance", 0, 71004), Kind("third-hand", "ThirdHand", 0, 71005), Kind("leader-book", "LeaderBook", 30, 71006),
            Kind("wind-shoes", "MoveSpeed", 30, 71007), Kind("plain-ring", "", 0, 71008, 71009));
        options.Problem().Should().BeNull();
        options.Find(71003)!.Value.Should().Be((4, SpecialItemEffect.Experience, 20));
        options.Excludes(71001, 71002).Should().BeTrue("one kind");
        options.Excludes(71001, 71003).Should().BeFalse();
        options.Excludes(71005, 71005).Should().BeTrue("the same item");
    }

    /// <summary>The start stops with the text of the entry (the section is read from the configuration like every other)</summary>
    [Fact]
    public void ABadEntryInTheConfiguration_StopsTheStart_WithTheText()
    {
        var settings = new Dictionary<string, string?>
        {
            ["Game:Special:Kinds:0:Name"] = "ring", ["Game:Special:Kinds:0:Items:0"] = "71001", ["Game:Special:Kinds:0:Effect"] = "Flying",
        };
        using var services = new ServiceCollection()
            .AddCoreServices(new ConfigurationBuilder().Build())
            .AddGameServices()
            .AddSingleton<IConfiguration>(new ConfigurationBuilder().AddPallasiteDefaults().AddInMemoryCollection(settings).Build())
            .BuildServiceProvider();

        var read = () => services.GetRequiredService<IOptions<GameOptions>>().Value;

        read.Should().Throw<OptionsValidationException>().WithMessage("*the effect 'Flying' is not known*");
    }

    /// <summary>A real-time special item is made with its end already written; a wearing-clock one with its minutes; any other item with nothing</summary>
    [Fact]
    public void ARealTimeItem_GetsItsEnd_WhenItIsMade()
    {
        var time = new FakeTimeProvider(DateTimeOffset.FromUnixTimeSeconds(1_800_000_000));
        var manager = new ItemManager(NullLogger<ItemManager>.Instance, Substitute.For<IFileProvider>(), Options.Create(new GameOptions()), time);
        var real = new ItemData { Id = 1, Type = (byte)EItemType.UNIQUE, Values = [120, 0, 1, 0, 0, 0] };
        var wear = new ItemData { Id = 2, Type = (byte)EItemType.UNIQUE, Values = [30, 0, 0, 0, 0, 0] };
        var plain = new ItemData { Id = 3, Type = (byte)EItemType.USE, Values = [120, 0, 1, 0, 0, 0] };

        manager.CreateItem(real).Sockets[2].Should().Be(1_800_000_120);
        manager.CreateItem(wear).Sockets[2].Should().Be(30);
        manager.CreateItem(plain).Sockets[2].Should().Be(0);
    }
}
