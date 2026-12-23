using AwesomeAssertions;
using Microsoft.Extensions.Configuration;
using Pallasite.Game.Extensions;
using Xunit;

namespace Game.Tests;

/// <summary>The monsters that look the same and are one for every quest (<c>Game:Quests:SameMonster</c>)</summary>
public class MonsterKindsTests
{
    private static QuestOptions ReadFrom(string executable)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "src", "Executables", executable, "appsettings.json"))) dir = dir.Parent;
        var file = Path.Combine(dir?.FullName ?? throw new FileNotFoundException(executable), "src", "Executables", executable, "appsettings.json");
        return new ConfigurationBuilder().AddJsonFile(file).Build().GetSection("Game:Quests").Get<QuestOptions>() ?? new QuestOptions();
    }

    [Theory]
    [InlineData("Single", 171u, 101u)]
    [InlineData("Single", 172u, 102u)]
    [InlineData("Single", 173u, 103u)]
    [InlineData("Single", 174u, 104u)]
    [InlineData("Single", 175u, 105u)]
    [InlineData("Single", 176u, 106u)]
    [InlineData("Single", 177u, 107u)]
    [InlineData("Single", 179u, 109u)]
    [InlineData("Game", 171u, 101u)]
    [InlineData("Game", 179u, 109u)]
    public void TheShippedPairs_MakeTheSecondKindTheFirst(string executable, uint second, uint first) =>
        ReadFrom(executable).KindOf(second).Should().Be(first);

    [Theory]
    [InlineData(101u)]
    [InlineData(108u)]
    [InlineData(178u)]
    [InlineData(20016u)]
    public void AnythingElse_IsItself(uint id)
    {
        foreach (var executable in new[] { "Single", "Game" }) ReadFrom(executable).KindOf(id).Should().Be(id);
    }

    [Fact]
    public void ShippedPairs_AreValid() => ReadFrom("Single").SameMonsterIsValid.Should().BeTrue();

    [Fact]
    public void NothingConfigured_NoIdChanges() => new QuestOptions().KindOf(171).Should().Be(171);

    [Fact]
    public void AMonsterPairedWithItself_OrAChain_IsRefused()
    {
        new QuestOptions { SameMonster = { [171] = 171 } }.SameMonsterIsValid.Should().BeFalse();
        new QuestOptions { SameMonster = { [171] = 101, [101] = 100 } }.SameMonsterIsValid.Should().BeFalse("101 is the first kind of one pair and the second of another");
        new QuestOptions { SameMonster = { [171] = 101, [172] = 101 } }.SameMonsterIsValid.Should().BeTrue("two second kinds of one first are fine");
    }
}
