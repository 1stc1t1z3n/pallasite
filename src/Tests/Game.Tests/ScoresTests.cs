using AwesomeAssertions;
using Core.Persistence;
using Game.Tests.Extensions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using NSubstitute;
using Pallasite;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Features;
using Pallasite.Game.Features;
using Pallasite.Game.Persistence;
using Pallasite.Game.Persistence.Entities;
using Pallasite.Game.Persistence.Entities.Guilds;
using Pallasite.Game.Persistence.Extensions;
using Pallasite.Tests;

#pragma warning disable xUnit1026 // the provider of a theory is read by InitializeAsync (TestDatabases.CurrentProvider)

namespace Game.Tests;

/// <summary>AR-04: the numbers of the features, on a real database (SQLite, MySQL and PostgreSQL)</summary>
public class ScoresTests(TestDatabases databases) : IAsyncLifetime
{
    private readonly WriteFailures _writeFailures = new();
    private readonly CommitFailures _commits = new();
    private readonly ISanctionService _sanctions = Substitute.For<ISanctionService>();
    private string _connectionString = "";
    private ServiceProvider _services = null!;
    private AsyncServiceScope _scope;
    private GameDbContext _db = null!;
    private uint[] _players = [];

    private sealed class Arena(IScores scores) : IFeature
    {
        public static string Id => "arena";
        public static void Configure(IFeatureBuilder feature) => feature.Add<Arena>();
        public IScores Scores { get; } = scores;
    }

    private sealed class Other(IScores scores) : IFeature
    {
        public static string Id => "other";
        public static void Configure(IFeatureBuilder feature) => feature.Add<Other>();
        public IScores Scores { get; } = scores;
    }

    private IScores Mine => _services.GetRequiredService<Arena>().Scores;

    private ServiceProvider Build() => new ServiceCollection()
        .AddPallasiteTestLogger()
        .AddSingleton(Substitute.For<IHostEnvironment>())
        .AddSingleton<IConfiguration>(_ => new ConfigurationBuilder().Build())
        .AddGameDatabase()
        .Configure<DatabaseOptions>(HostingOptions.MODE_GAME, opts =>
        {
            opts.ConnectionString = _connectionString;
            opts.Provider = TestDatabases.CurrentProvider;
        })
        .AddSingleton<IInterceptor>(_writeFailures)
        .AddSingleton<IInterceptor>(_commits)
        .AddSingleton(_sanctions)
        .AddFeature<Arena>().AddFeature<Other>()
        .BuildServiceProvider();

    public async ValueTask InitializeAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        _connectionString = await databases.CreateAsync(TestDatabases.CurrentProvider);
        _services = Build();
        _scope = _services.CreateAsyncScope();
        _db = _scope.ServiceProvider.GetRequiredService<GameDbContext>();
        await _db.Database.MigrateAsync(ct);
        _sanctions.BannedAmongAsync(null!, ct).ReturnsForAnyArgs([]);
        var players = _scope.ServiceProvider.GetRequiredService<IDbPlayerRepository>();
        for (var i = 0; i < 4; i++)
        {
            await players.CreateAsync(new PlayerData { AccountId = Guid.NewGuid(), Name = $"Player{i}", Level = (byte)(60 + i * 10) });
        }

        _players = await _db.Players.Where(x => x.Name.StartsWith("Player")).OrderBy(x => x.Name).Select(x => x.Id).ToArrayAsync(ct);
    }

    public async ValueTask DisposeAsync()
    {
        if (_services is null) return; // skipped before the database was built (no Docker)
        await _db.DisposeAsync();
        await _scope.DisposeAsync();
        await _services.DisposeAsync();
    }

    private static ScoreChange Points(uint player, int add) => new("points", player, add, Start: 1000);

    private Task<IReadOnlyDictionary<string, int>> OfAsync(int player) =>
        Mine.GetAsync(_players[player], TestContext.Current.CancellationToken);

    [Theory]
    [MemberData(nameof(TestDatabases.All), MemberType = typeof(TestDatabases))]
    public async Task ACallWithTooManyChanges_Throws_AndChangesNothingAsync(DatabaseProvider provider)
    {
        var ct = TestContext.Current.CancellationToken;
        var many = Enumerable.Range(0, ScoreChange.MaxChanges + 1).Select(_ => Points(_players[0], 1)).ToArray();

        var act = () => Mine.AddAsync(many, ct);

        await act.Should().ThrowAsync<ArgumentOutOfRangeException>();
        (await OfAsync(0)).Should().BeEmpty();
        (await Mine.AddAsync(many.Take(ScoreChange.MaxChanges).ToArray(), ct)).Should().BeTrue();
    }

    [Theory]
    [MemberData(nameof(TestDatabases.All), MemberType = typeof(TestDatabases))]
    public async Task Adding_StartsFromTheStart_AndStaysInTheLimitsAsync(DatabaseProvider provider)
    {
        var ct = TestContext.Current.CancellationToken;
        (await OfAsync(0)).Should().BeEmpty();

        (await Mine.AddAsync([Points(_players[0], 16), Points(_players[1], -16), new("wins", _players[0], 1)], ct)).Should().BeTrue();
        (await Mine.AddAsync([Points(_players[0], 16)], ct)).Should().BeTrue();

        (await OfAsync(0)).Should().BeEquivalentTo(new Dictionary<string, int> { ["points"] = 1032, ["wins"] = 1 });
        (await OfAsync(1)).Should().BeEquivalentTo(new Dictionary<string, int> { ["points"] = 984 });

        await Mine.AddAsync([new("low", _players[0], 20)], ct);
        for (var i = 0; i < 2; i++) // the second changes nothing, and is not taken for a row that is missing
        {
            (await Mine.AddAsync([new("low", _players[0], -30)], ct)).Should().BeTrue();
            (await OfAsync(0))["low"].Should().Be(0);
        }

        for (var i = 0; i < 3; i++) (await Mine.AddAsync([new("high", _players[0], ScoreChange.MaxValue)], ct)).Should().BeTrue();
        (await OfAsync(0))["high"].Should().Be(ScoreChange.MaxValue);
    }

    [Theory]
    [MemberData(nameof(TestDatabases.All), MemberType = typeof(TestDatabases))]
    public async Task AllOrNothing_WhenTheDatabaseRefusesOneAsync(DatabaseProvider provider)
    {
        var ct = TestContext.Current.CancellationToken;
        await Mine.AddAsync([Points(_players[0], 0), Points(_players[1], 0)], ct);
        _writeFailures.On("INSERT", "PlayerScores"); // the third has no row yet

        (await Mine.AddAsync([.. _players.Select(x => Points(x, 10))], ct)).Should().BeFalse("it is told, not thrown");
        ((await OfAsync(0))["points"], (await OfAsync(1))["points"], (await OfAsync(2)).Count).Should().Be((1000, 1000, 0));

        _writeFailures.Stop();
        (await Mine.AddAsync([.. _players.Select(x => Points(x, 10))], ct)).Should().BeTrue();
        (await OfAsync(3))["points"].Should().Be(1010);
    }

    [Fact]
    public async Task ACommitRefusedAsBusy_IsTriedAgain_AndTheNumbersCountOnceAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await Mine.AddAsync([Points(_players[0], 0)], ct);
        _commits.Refusals = 1;

        (await Mine.AddAsync([Points(_players[0], 10)], ct)).Should().BeTrue();

        _commits.Refused.Should().Be(1);
        (await OfAsync(0))["points"].Should().Be(1010, "the refused try wrote nothing and the second counted once");
    }

    [Fact]
    public async Task ACommitAlwaysRefusedAsBusy_LeavesNothingHalfDone_AndIsToldAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await Mine.AddAsync([Points(_players[0], 0), Points(_players[1], 0)], ct);
        _commits.Refusals = 100;

        (await Mine.AddAsync([Points(_players[0], 10), Points(_players[1], 10)], ct)).Should().BeFalse("it is told, not thrown");

        _commits.Refusals = 0;
        ((await OfAsync(0))["points"], (await OfAsync(1))["points"]).Should().Be((1000, 1000));
    }

    [Theory]
    [MemberData(nameof(TestDatabases.All), MemberType = typeof(TestDatabases))]
    public async Task ADeletedCharacter_IsLeftOut_AndItsNumbersGoWithItAsync(DatabaseProvider provider)
    {
        var ct = TestContext.Current.CancellationToken;
        await Mine.AddAsync([.. _players.Select(x => Points(x, 0))], ct);
        await _db.Players.Where(x => x.Id == _players[2]).ExecuteDeleteAsync(ct);
        (await _db.PlayerScores.CountAsync(ct)).Should().Be(3, "the database takes them with the character");

        (await Mine.AddAsync([.. _players.Select(x => Points(x, 5))], ct)).Should().BeTrue();

        (await _db.PlayerScores.AsNoTracking().Select(x => x.Value).ToListAsync(ct)).Should().Equal(1005, 1005, 1005);
    }

    [Theory]
    [MemberData(nameof(TestDatabases.All), MemberType = typeof(TestDatabases))]
    public async Task SetTo_EndsAStreak_AndRaiseTo_KeepsTheBestAsync(DatabaseProvider provider)
    {
        var ct = TestContext.Current.CancellationToken;
        var p = _players[0];
        async Task<(int Streak, int Best)> AfterAsync(params ScoreChange[] changes)
        {
            (await Mine.AddAsync(changes, ct)).Should().BeTrue();
            var all = await OfAsync(0);
            return (all["streak"], all["best"]);
        }

        (await AfterAsync(new ScoreChange("streak", p, 1), ScoreChange.RaiseTo("best", p, "streak"))).Should().Be((1, 1));
        (await AfterAsync(new ScoreChange("streak", p, 1), ScoreChange.RaiseTo("best", p, "streak"))).Should().Be((2, 2));
        (await AfterAsync(new ScoreChange("streak", p, 1), ScoreChange.RaiseTo("best", p, "streak"))).Should().Be((3, 3));
        (await AfterAsync(ScoreChange.SetTo("streak", p, 0), ScoreChange.RaiseTo("best", p, "streak"))).Should().Be((0, 3), "a loss ends the streak, the best stays");
        (await AfterAsync(new ScoreChange("streak", p, 1), ScoreChange.RaiseTo("best", p, "streak"))).Should().Be((1, 3));
        (await Mine.AddAsync([ScoreChange.SetTo("streak", _players[1], 0), ScoreChange.RaiseTo("best", _players[1], "streak")], ct)).Should().BeTrue();
        (await OfAsync(1)).Should().Equal(new Dictionary<string, int> { ["streak"] = 0, ["best"] = 0 }, "a first result that is a loss has a row of zero");
    }

    [Theory]
    [MemberData(nameof(TestDatabases.All), MemberType = typeof(TestDatabases))]
    public async Task TheRecentEntries_KeepTheNewestTen_NewestFirst_WithTheOtherNameFromTheCharactersAsync(DatabaseProvider provider)
    {
        var ct = TestContext.Current.CancellationToken;
        for (var i = 0; i < ScoreEntry.Keep + 2; i++)
        {
            (await Mine.AddAsync([], [new ScoreEntry("last", _players[0], _players[1 + i % 2], i, (byte)(i % 3))], ct)).Should().BeTrue();
        }

        await Mine.AddAsync([], [new ScoreEntry("last", _players[1], _players[0], 5, 0)], ct); // another character's list is not trimmed by this one
        var recent = await Mine.RecentAsync(_players[0], "last", ct);
        recent.Select(x => x.Points).Should().Equal(11, 10, 9, 8, 7, 6, 5, 4, 3, 2);
        recent[0].Should().Match<ScoreRecord>(x => x.OtherName == "Player2" && x.OtherLevel == 80 && x.Outcome == 2 && x.At > DateTime.UtcNow.AddMinutes(-5));
        (await _db.PlayerScoreEntries.CountAsync(x => x.PlayerId == _players[0], ct)).Should().Be(ScoreEntry.Keep, "the oldest are deleted, not just hidden");
        (await Mine.RecentAsync(_players[1], "last", ct)).Should().ContainSingle().Which.OtherName.Should().Be("Player0");

        // the opponent's character is deleted: the row stays, with no name
        await _db.Players.Where(x => x.Id == _players[2]).ExecuteDeleteAsync(ct);
        var after = await Mine.RecentAsync(_players[0], "last", ct);
        after.Should().HaveCount(ScoreEntry.Keep);
        after[0].Should().Match<ScoreRecord>(x => x.OtherName == "" && x.OtherLevel == 0 && x.OtherId == _players[2]);
        (await Mine.RecentAsync(_players[0], "other-list", ct)).Should().BeEmpty();
    }

    [Theory]
    [MemberData(nameof(TestDatabases.All), MemberType = typeof(TestDatabases))]
    public async Task AResultWithItsEntry_IsOneUnit_NoHalfWhenTheEntryCannotBeWrittenAsync(DatabaseProvider provider)
    {
        var ct = TestContext.Current.CancellationToken;
        await Mine.AddAsync([Points(_players[0], 0)], ct);
        _writeFailures.On("INSERT", "PlayerScoreEntries");

        var change = new[] { Points(_players[0], 16), new ScoreChange("streak", _players[0], 1) };
        (await Mine.AddAsync(change, [new ScoreEntry("last", _players[0], _players[1], 16, 0)], ct)).Should().BeFalse("it is told, not thrown");
        (await OfAsync(0)).Should().Equal(new Dictionary<string, int> { ["points"] = 1000 }, "neither the points nor the streak were written");
        (await _db.PlayerScoreEntries.CountAsync(ct)).Should().Be(0);

        _writeFailures.Stop();
        (await Mine.AddAsync(change, [new ScoreEntry("last", _players[0], _players[1], 16, 0)], ct)).Should().BeTrue();
        ((await OfAsync(0))["points"], await _db.PlayerScoreEntries.CountAsync(ct)).Should().Be((1016, 1));
    }

    [Theory]
    [MemberData(nameof(TestDatabases.All), MemberType = typeof(TestDatabases))]
    public async Task TheBest_CarryTheClassAndTheGuildName_FromTheirTablesAsync(DatabaseProvider provider)
    {
        var ct = TestContext.Current.CancellationToken;
        await Mine.AddAsync([.. _players.Select((x, i) => Points(x, i * 10))], ct);
        var now = DateTime.UtcNow;
        var guild = new Guild { Name = "Alpha", OwnerId = _players[3], MaxMemberCount = 10, CreatedAt = now, UpdatedAt = now };
        _db.Guilds.Add(guild);
        await _db.SaveChangesAsync(ct);
        _db.GuildRanks.Add(new GuildRank { GuildId = guild.Id, Position = 0, Name = "Chief" });
        await _db.SaveChangesAsync(ct);
        _db.GuildMembers.Add(new GuildMember { GuildId = guild.Id, PlayerId = _players[3], RankPosition = 0, IsLeader = true });
        await _db.SaveChangesAsync(ct);
        await _db.Players.Where(x => x.Id == _players[2]).ExecuteUpdateAsync(x => x.SetProperty(p => p.PlayerClass, (byte)5), ct);

        var top = await Mine.TopAsync(new ScoreQuery("points", 4), ct);

        top.Select(x => (x.Name, x.Guild, x.Class)).Should().Equal(("Player3", "Alpha", (byte)0), ("Player2", "", (byte)5), ("Player1", "", (byte)0), ("Player0", "", (byte)0));
    }

    [Theory]
    [MemberData(nameof(TestDatabases.All), MemberType = typeof(TestDatabases))]
    public async Task AnErasedAccount_LeavesNoNumberAsync(DatabaseProvider provider)
    {
        var ct = TestContext.Current.CancellationToken;
        await Mine.AddAsync([Points(_players[0], 0), Points(_players[1], 0)], ct);
        var account = await _db.Players.Where(x => x.Id == _players[0]).Select(x => x.AccountId).SingleAsync(ct);

        (await _scope.ServiceProvider.GetRequiredService<GameAccountEraser>().EraseAsync(account, ct)).Should().Be(GameErasure.Done);

        (await _db.PlayerScores.Select(x => x.PlayerId).ToListAsync(ct)).Should().Equal(_players[1]);
    }

    [Theory]
    [MemberData(nameof(TestDatabases.All), MemberType = typeof(TestDatabases))]
    public async Task AddsAtTheSameMoment_OfTwoProcesses_AllCountAsync(DatabaseProvider provider)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var second = Build();
        IScores[] processes = [Mine, second.GetRequiredService<Arena>().Scores];
        await Mine.AddAsync([Points(_players[0], 0), Points(_players[1], 0)], ct);

        for (var round = 0; round < 5; round++) // 40 at a time: PostgreSQL has 100 connections
        {
            var saved = await Task.WhenAll(Enumerable.Range(0, 40).Select(i => processes[i % 2].AddAsync(
                i % 4 < 2 // the two in one order and in the other
                    ? [Points(_players[0], 1), Points(_players[1], -1)]
                    : [Points(_players[1], -1), Points(_players[0], 1)], ct)));
            saved.Should().OnlyContain(x => x);
        }

        ((await OfAsync(0))["points"], (await OfAsync(1))["points"]).Should().Be((1200, 800));
    }

    [Theory]
    [MemberData(nameof(TestDatabases.All), MemberType = typeof(TestDatabases))]
    public async Task AFeature_ReadsAndWritesOnlyItsOwnAsync(DatabaseProvider provider)
    {
        var ct = TestContext.Current.CancellationToken;
        var other = _services.GetRequiredService<Other>().Scores;
        await Mine.AddAsync([Points(_players[0], 7)], ct);

        (await other.GetAsync(_players[0], ct)).Should().BeEmpty();
        (await other.TopAsync(new ScoreQuery("points", 10), ct)).Should().BeEmpty();
        await other.AddAsync([new("points", _players[0], 1), new("played", _players[0], 50)], ct); // the same names

        (await OfAsync(0)).Should().BeEquivalentTo(new Dictionary<string, int> { ["points"] = 1007 });
        (await Mine.TopAsync(new ScoreQuery("points", 10, AtLeastIn: "played", AtLeast: 1), ct)).Should().BeEmpty("not by the other's either");
        typeof(IScores).GetMethods().SelectMany(x => x.GetParameters()).Concat(
                typeof(ScoreChange).GetConstructors().Concat(typeof(ScoreQuery).GetConstructors()).SelectMany(x => x.GetParameters()))
            .Should().NotContain(x => x.Name!.Contains("feature", StringComparison.OrdinalIgnoreCase), "no call takes the name of a feature");
    }

    // S2-82: before the sanctions service has answered once for a list, a read would show banned characters: it is not ready instead
    [Fact]
    public async Task TheBest_BeforeTheFirstAnswerOfTheSanctions_AreNotReady_AndAfterItAreServedAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await Mine.AddAsync([.. _players.Select((x, i) => Points(x, i * 10))], ct);
        _sanctions.BannedAmongAsync(null!, ct).ReturnsForAnyArgs(Task.FromException<IReadOnlyList<Guid>>(new IOException("the auth server is away")));

        var early = () => Mine.TopAsync(new("points", 3), ct);
        await early.Should().ThrowAsync<Pallasite.Game.Management.RankingNotReadyException>();

        _sanctions.BannedAmongAsync(null!, ct).ReturnsForAnyArgs([]);
        (await Mine.TopAsync(new("points", 3), ct)).Should().HaveCount(3);
        _sanctions.BannedAmongAsync(null!, ct).ReturnsForAnyArgs(Task.FromException<IReadOnlyList<Guid>>(new IOException("away again")));
        (await Mine.TopAsync(new("points", 3), ct)).Should().HaveCount(3, "after one answer, the last known ones are used");
    }

    [Theory]
    [MemberData(nameof(TestDatabases.All), MemberType = typeof(TestDatabases))]
    public async Task TheBest_InOrder_OfALevel_WithoutTheStaffAndTheBannedAsync(DatabaseProvider provider)
    {
        var ct = TestContext.Current.CancellationToken;
        await Mine.AddAsync([.. _players.Select((x, i) => Points(x, i * 10)), .. _players.Select((x, i) => new ScoreChange("played", x, 8 + i))], ct);
        await Mine.AddAsync([Points(1, 500)], ct); // the seeded character, a GM
        async Task<IEnumerable<string>> TopAsync(ScoreQuery query) =>
            (await Mine.TopAsync(query, ct)).Select(x => $"{x.Rank} {x.Name} {x.Level} {x.Value}");

        (await TopAsync(new("points", 3))).Should().Equal("1 Player3 90 1030", "2 Player2 80 1020", "3 Player1 70 1010");
        (await TopAsync(new("points", 10, 50, 74))).Should().Equal("1 Player1 70 1010", "2 Player0 60 1000");
        (await TopAsync(new("points", 10, AtLeastIn: "played", AtLeast: 10))).Should().Equal("1 Player3 90 1030", "2 Player2 80 1020");

        var banned = await _db.Players.Where(x => x.Id == _players[3]).Select(x => x.AccountId).SingleAsync(ct);
        _sanctions.BannedAmongAsync(null!, ct).ReturnsForAnyArgs([banned]);
        (await TopAsync(new("points", 2))).Should().Equal("1 Player2 80 1020", "2 Player1 70 1010");
        _sanctions.BannedAmongAsync(null!, ct).ReturnsForAnyArgs(Task.FromException<IReadOnlyList<Guid>>(new IOException("the auth server is away")));
        (await TopAsync(new("points", 1))).Should().Equal(["1 Player2 80 1020"], "the ones known from the last time stay out");
    }

    [Fact]
    public async Task TheBestOfMany_AreReadByTheIndexAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var command = _db.Database.GetDbConnection().CreateCommand();
        await _db.Database.OpenConnectionAsync(ct);
#pragma warning disable CA2100 // the query of the model, with constants
        var query = _db.PlayerScores.Where(x => x.Feature == "arena" && x.List == "points")
            .OrderByDescending(x => x.Value).ThenBy(x => x.PlayerId).Take(100).ToQueryString();
        // the parameters come before it as commands of the sqlite shell
        command.CommandText = "EXPLAIN QUERY PLAN " + query[query.IndexOf("SELECT", StringComparison.Ordinal)..].Replace("@p", "100", StringComparison.Ordinal);
#pragma warning restore CA2100
        var steps = new List<string>();
        await using (var reader = await command.ExecuteReaderAsync(ct))
        {
            while (await reader.ReadAsync(ct)) steps.Add(reader.GetString(3));
        }

        steps.Should().ContainMatch("*INDEX IX_PlayerScores_Feature_List_Value_PlayerId*").And.NotContainMatch("*TEMP B-TREE*").And.NotContainMatch("SCAN*");
    }

    [Theory]
    [InlineData("")]
    [InlineData("Points")]
    [InlineData("points\n")]
    [InlineData("a23456789012345678901234567890123")]
    public async Task ABadListOrNumber_IsAMistakeOfTheFeature_AndThrowsAsync(string list)
    {
        var ct = TestContext.Current.CancellationToken;
        await FluentActions.Awaiting(() => Mine.AddAsync([new(list, 1, 1)], ct)).Should().ThrowAsync<ArgumentException>();
        await FluentActions.Awaiting(() => Mine.AddAsync([new("points", 1, ScoreChange.MaxValue + 1)], ct)).Should().ThrowAsync<ArgumentException>();
        await FluentActions.Awaiting(() => Mine.TopAsync(new(list, 1), ct)).Should().ThrowAsync<ArgumentException>();
        await FluentActions.Awaiting(() => Mine.TopAsync(new("points", 101), ct)).Should().ThrowAsync<ArgumentException>();
    }
}
