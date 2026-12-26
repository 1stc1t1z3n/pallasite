using AwesomeAssertions;
using Core.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Pallasite;
using Pallasite.API;
using Pallasite.API.Game.Guild;
using Pallasite.Game;
using Pallasite.Game.Extensions;
using Pallasite.Game.Persistence;
using Pallasite.Game.Persistence.Extensions;
using Xunit;

namespace Game.Tests;

/// <summary>CG-12: the six guild skills, their points and the guild's spirit (docs/design/guilds.md): the tables, then the one owner of the rows</summary>
public class GuildSkillsTests
{
    // percent of each skill at levels 1 to 7: life, spirit, defence, the two speeds, the critical chance, the casting speed
    public static TheoryData<int, int[]> Percents => new()
    {
        { 0, [2, 5, 8, 11, 14, 17, 20] },
        { 1, [2, 5, 8, 11, 14, 17, 20] },
        { 2, [1, 2, 4, 5, 7, 8, 10] },
        { 3, [2, 4, 6, 8, 10, 12, 15] },
        { 4, [7, 14, 21, 28, 35, 42, 50] },
        { 5, [7, 14, 21, 28, 35, 42, 50] },
    };

    [Theory]
    [MemberData(nameof(Percents))]
    public void Percent_IsTheMaximumTimesTheLevelOverSeven_CutDown_AndTheWikiNumberAtSeven(int skill, int[] expected)
    {
        Enumerable.Range(1, 7).Select(l => GuildSkills.Percent(skill, l)).Should().Equal(expected);
        GuildSkills.Percent(skill, 0).Should().Be(0);
        GuildSkills.Percent(skill, 8).Should().Be(0);
    }

    [Fact]
    public void TheCost_IsTheSameForAllSix_AndZeroBelowLevelOne()
    {
        Enumerable.Range(1, 7).Select(GuildSkills.Cost).Should().Equal(171, 192, 214, 235, 257, 278, 300);
        GuildSkills.Cost(0).Should().Be(0);
    }

    [Theory]
    [InlineData(1, 400)]
    [InlineData(2, 500)]
    [InlineData(20, 2300)]
    public void TheMaximumSpirit_IsFourHundredPlusAHundredForEachLevelAfterTheFirst(int level, int max) =>
        GuildSkills.MaxSpirit(level).Should().Be(max);

    [Fact]
    public void ASpiritNeverSaved_IsFull_AndASavedOneIsNeverAboveTheMaximum()
    {
        GuildSkills.SpiritNow(20, null).Should().Be(2300);
        GuildSkills.SpiritNow(3, 120).Should().Be(120);
        GuildSkills.SpiritNow(1, 900).Should().Be(400);
    }

    [Fact]
    public void ThePointsFree_AreOnePerLevelAfterTheFirst_MinusTheLevelsGiven_NeverBelowZero()
    {
        GuildSkills.PointsFree(1, [0, 0, 0, 0, 0, 0]).Should().Be(0);
        GuildSkills.PointsFree(20, [0, 0, 0, 0, 0, 0]).Should().Be(19);
        GuildSkills.PointsFree(20, [7, 7, 5, 0, 0, 0]).Should().Be(0);
        GuildSkills.PointsFree(3, [7, 0, 0, 0, 0, 0]).Should().Be(0, "a guild with fewer levels than it had never goes below 0");
    }

    [Fact]
    public void TheIds_AreTheSix_AndTheOnePassiveOneIsNotAmongThem()
    {
        Enumerable.Range(150, 10).Select(i => GuildSkills.IndexOf((uint)i)).Should().Equal(-1, -1, 0, 1, 2, 3, 4, 5, -1, -1);
    }

    [Fact]
    public void TheSpiritOnTheWire_StopsAt65535()
    {
        GuildSkills.Wire(2300).Should().Be(2300);
        GuildSkills.Wire(70_000).Should().Be(65535);
    }

    [Fact]
    public void AnOptionArray_ThatIsTooShortOrZero_FallsBackToTheDefault()
    {
        GuildSkills.Option([300, 0], 0, 9).Should().Be(300);
        GuildSkills.Option([300, 0], 1, 9).Should().Be(9);
        GuildSkills.Option([300], 5, 9).Should().Be(9);
        GuildSkills.Option(null, 0, 9).Should().Be(9);
        new GuildOptions().SkillSeconds.Should().Equal(300, 300, 180, 180, 180, 180);
        new GuildOptions().SkillWaitSeconds.Should().Equal(600, 600, 480, 480, 480, 480);
    }

    [Fact]
    public void EveryEffect_HasItsApplyTypes_Acceleration_HasTwo()
    {
        Enumerable.Range(0, 6).Select(i => GuildSkills.Applies(i).Length).Should().Equal(1, 1, 1, 2, 1, 1);
    }

    // --- the rows: the database is the one owner, each change is one conditional update ---

    private static async Task<(ServiceProvider Services, GuildManager Manager, uint GuildId)> SetupAsync()
    {
        var collection = new ServiceCollection();
        collection.AddOptions<DatabaseOptions>(HostingOptions.MODE_GAME).Configure(x =>
        {
            x.Provider = DatabaseProvider.SQLITE;
            x.ConnectionString = "Data Source=guild_skills.db";
        });
        var services = collection
            .AddSingleton<TimeProvider>(new FakeTimeProvider())
            .Configure<GameOptions>(_ => { })
            .AddLogging()
            .AddGameDatabase()
            .AddSingleton(Substitute.For<IHostEnvironment>())
            .AddSingleton<IConfiguration>(new ConfigurationBuilder().Build())
            .AddSingleton(Substitute.For<IGuildExperienceManager>())
            .AddSingleton<IGuildManager, GuildManager>()
            .BuildServiceProvider();
        var experience = services.GetRequiredService<IGuildExperienceManager>();
        experience.GetNeededExperience(1).Returns(600_000u);
        experience.GetNeededExperience(2).Returns(1_800_000u);
        experience.GetMaxPlayers(2).Returns((ushort)34);
        experience.GetMaxPlayers(1).Returns((ushort)32);
        experience.GetNeededExperience(3).Returns(2_000_000u);
        experience.GetMaxPlayers(4).Returns((ushort)36);
        var db = services.GetRequiredService<GameDbContext>();
        await db.Database.EnsureDeletedAsync();
        await db.Database.MigrateAsync();
        var guild = await services.GetRequiredService<IGuildManager>().CreateGuildAsync("Skilled", 1);
        return (services, (GuildManager)services.GetRequiredService<IGuildManager>(), guild.Id);
    }

    [Fact]
    public async Task Raise_NeedsAFreePoint_ThenTakesOneEachTime_AndStopsAtSevenAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (services, guilds, id) = await SetupAsync();
        await using var _ = services;
        (await guilds.RaiseSkillAsync(id, 0, ct)).Should().BeFalse("a level 1 guild has no point");

        await LevelAsync(services, id, 4); // 3 points
        (await guilds.RaiseSkillAsync(id, 2, ct)).Should().BeTrue();
        (await guilds.RaiseSkillAsync(id, 2, ct)).Should().BeTrue();
        (await guilds.RaiseSkillAsync(id, 5, ct)).Should().BeTrue();
        (await guilds.RaiseSkillAsync(id, 0, ct)).Should().BeFalse("the third point is spent");
        (await ReadAsync(guilds, id)).SkillLevels.Should().Equal(0, 0, 2, 0, 0, 1);

        await LevelAsync(services, id, 20); // 19 points, 3 spent
        for (var i = 0; i < 5; i++) (await guilds.RaiseSkillAsync(id, 2, ct)).Should().BeTrue();
        (await guilds.RaiseSkillAsync(id, 2, ct)).Should().BeFalse("7 is the most");
        (await guilds.RaiseSkillAsync(id, 6, ct)).Should().BeFalse("only six skills");
        (await ReadAsync(guilds, id)).SkillLevels[2].Should().Be(7);
    }

    [Fact]
    public async Task TwoRaisesWithOnePointLeft_OnlyOneWinsAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (services, guilds, id) = await SetupAsync();
        await using var _ = services;
        await LevelAsync(services, id, 2); // 1 point
        var results = new[] { await guilds.RaiseSkillAsync(id, 0, ct), await guilds.RaiseSkillAsync(id, 1, ct) };
        results.Count(x => x).Should().Be(1);
        (await ReadAsync(guilds, id)).SkillLevels.Sum(x => x).Should().Be(1);
    }

    [Fact]
    public async Task Spend_TakesFromAFullSpirit_AndRefusesWhenThereIsLessAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (services, guilds, id) = await SetupAsync();
        await using var _ = services;
        (await ReadAsync(guilds, id)).Spirit.Should().BeNull("a new guild starts full");
        (await guilds.SpendSpiritAsync(id, 300, ct)).Should().BeTrue();
        (await ReadAsync(guilds, id)).Spirit.Should().Be(100);
        (await guilds.SpendSpiritAsync(id, 171, ct)).Should().BeFalse();
        (await ReadAsync(guilds, id)).Spirit.Should().Be(100, "a refusal takes nothing");
        (await guilds.SpendSpiritAsync(id, 100, ct)).Should().BeTrue();
        (await ReadAsync(guilds, id)).Spirit.Should().Be(0);
    }

    [Fact]
    public async Task GivingBack_NeverGoesAboveTheMaximum_AndAFullSpiritStaysFullAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (services, guilds, id) = await SetupAsync();
        await using var _ = services;
        await guilds.GiveBackSpiritAsync(id, 171, ct);
        (await ReadAsync(guilds, id)).Spirit.Should().BeNull("full is full");
        await guilds.SpendSpiritAsync(id, 300, ct);
        await guilds.GiveBackSpiritAsync(id, 171, ct);
        (await ReadAsync(guilds, id)).Spirit.Should().Be(271);
        await guilds.GiveBackSpiritAsync(id, 300, ct);
        (await ReadAsync(guilds, id)).Spirit.Should().Be(400);
    }

    [Fact]
    public async Task Fill_AddsOnlyWhileItFits_AndAFullSpiritTakesNothingAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (services, guilds, id) = await SetupAsync();
        await using var _ = services;
        (await guilds.FillSpiritAsync(id, 1, ct)).Should().BeFalse("a new guild is full");
        await guilds.SpendSpiritAsync(id, 300, ct); // 100 left, 300 missing
        (await guilds.FillSpiritAsync(id, 301, ct)).Should().BeFalse("more than is missing");
        (await guilds.FillSpiritAsync(id, 200, ct)).Should().BeTrue();
        (await ReadAsync(guilds, id)).Spirit.Should().Be(300);
        (await guilds.FillSpiritAsync(id, 100, ct)).Should().BeTrue();
        (await guilds.FillSpiritAsync(id, 1, ct)).Should().BeFalse();
        (await ReadAsync(guilds, id)).Spirit.Should().Be(400);
    }

    [Fact]
    public async Task AGuildThatGainsALevel_IsFullAgain_AndKeepsItsSkillsAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (services, guilds, id) = await SetupAsync();
        await using var _ = services;
        await LevelAsync(services, id, 3);
        await guilds.RaiseSkillAsync(id, 4, ct);
        await guilds.SpendSpiritAsync(id, 300, ct);
        (await guilds.AddExperienceAsync(1, id, 2_000_000, ct)).Should().Be(2_000_000u);
        var guild = await ReadAsync(guilds, id);
        guild.Level.Should().Be(4);
        guild.Spirit.Should().BeNull("a level gained fills it completely");
        guild.SkillLevels[4].Should().Be(1);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public async Task TheMaximumOfTheSpirit_IsTheSameInTheUpdatesAndInTheCodeAsync(byte level)
    {
        var ct = TestContext.Current.CancellationToken;
        var (services, guilds, id) = await SetupAsync();
        await using var _ = services;
        await LevelAsync(services, id, level);
        GuildSkills.MaxSpirit(level).Should().Be(GuildSpirit.Max(level));
        (await guilds.FillSpiritAsync(id, 1, ct)).Should().BeFalse("a spirit never saved is the maximum of the level in the update too");
        (await guilds.SpendSpiritAsync(id, GuildSkills.MaxSpirit(level), ct)).Should().BeTrue();
        (await ReadAsync(guilds, id)).Spirit.Should().Be(0, "the update's maximum is the code's, to the point");
        (await guilds.SpendSpiritAsync(id, 1, ct)).Should().BeFalse();
        (await guilds.FillSpiritAsync(id, GuildSkills.MaxSpirit(level), ct)).Should().BeTrue();
        (await guilds.FillSpiritAsync(id, 1, ct)).Should().BeFalse();
    }

    private static async Task LevelAsync(ServiceProvider services, uint id, byte level) =>
        await services.GetRequiredService<GameDbContext>().Guilds.Where(x => x.Id == id)
            .ExecuteUpdateAsync(x => x.SetProperty(g => g.Level, level), TestContext.Current.CancellationToken);

    private static async Task<GuildData> ReadAsync(GuildManager guilds, uint id) =>
        (await guilds.GetGuildByIdAsync(id, TestContext.Current.CancellationToken))!;
}
