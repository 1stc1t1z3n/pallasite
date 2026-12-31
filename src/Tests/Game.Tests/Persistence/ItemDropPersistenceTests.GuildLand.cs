#pragma warning disable CA2025 // every claim is awaited before the second queue goes
using AwesomeAssertions;
using Core.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Pallasite.Game.Persistence;
using Pallasite.Game.Persistence.Entities;
using Pallasite.Game.Persistence.Entities.Guilds;
using Pallasite.Tests;
using Xunit;

namespace Game.Tests;

// CG-14: a plot is taken and its price paid in one write unit; the database alone decides who owns it
public partial class ItemDropPersistenceTests
{
    private async Task<uint> LedGuildAsync()
    {
        var now = DateTime.UtcNow;
        var guild = new Guild { Name = "Land" + Guid.NewGuid().ToString("N")[..6], OwnerId = PLAYER_ID, Level = 10, MaxMemberCount = 32, CreatedAt = now, UpdatedAt = now };
        _db.Guilds.Add(guild);
        _db.GuildMembers.RemoveRange(_db.GuildMembers.Where(x => x.PlayerId == PLAYER_ID));
        await _db.SaveChangesAsync(TestContext.Current.CancellationToken);
        _db.GuildMembers.Add(new GuildMember { GuildId = guild.Id, PlayerId = PLAYER_ID, RankPosition = 1, IsLeader = true });
        _db.GuildRanks.Add(new GuildRank { GuildId = guild.Id, Position = 1, Name = "leader" });
        await _db.SaveChangesAsync(TestContext.Current.CancellationToken);
        return guild.Id;
    }

    private static async Task ClaimAsync(WriteBehindQueue queue, uint plot, uint guild)
    {
        using var unit = queue.BeginCommitUnit();
        queue.ClaimGuildLand(PLAYER_ID, plot, guild, DateTime.UtcNow, null);
        await unit.CommitAsync();
    }

    private async Task<List<(uint, uint)>> PlotsAsync() =>
        (await _db.GuildLands.AsNoTracking().ToListAsync(TestContext.Current.CancellationToken)).Select(x => (x.PlotId, x.GuildId)).ToList();

    [Fact]
    public async Task APlot_HasOneOwner_AndAGuildOnePlot_AlsoWithTwoWritersAtOnceAsync()
    {
        var guild = await LedGuildAsync();
        using var other = new WriteBehindQueue(_services.GetRequiredService<IServiceScopeFactory>(), NullLogger<WriteBehindQueue>.Instance)
        {
            RetryBaseDelay = TimeSpan.FromMilliseconds(1) // a second process on the same database
        };

        // one guild, two plots at once
        var both = new[] { ClaimAsync(Queue, 1, guild), ClaimAsync(other, 2, guild) };
        await Task.WhenAll(both).ContinueWith(_ => { }, TestContext.Current.CancellationToken, TaskContinuationOptions.None, TaskScheduler.Default);

        both.Count(x => x.IsCompletedSuccessfully).Should().Be(1);
        both.Single(x => !x.IsCompletedSuccessfully).Exception!.InnerException.Should().BeOfType<StorageConflictException>();
        var taken = (await PlotsAsync()).Should().ContainSingle().Subject;

        // the same plot again, by the same leader or anybody: refused
        var again = () => ClaimAsync(other, taken.Item1, guild);
        await again.Should().ThrowAsync<StorageConflictException>();
    }

    /// <summary>
    /// Two processes: the other one has claimed the plot and not committed yet, so our claim reads it as free and its insert meets the key.
    /// SQLite takes one writer at a time, so there the claim only starts to read after the commit; MySQL and PostgreSQL show the race
    /// </summary>
    [Theory]
    [MemberData(nameof(TestDatabases.All), MemberType = typeof(TestDatabases))]
    public async Task APlotTakenWhileItIsBeingClaimed_IsACleanRefusal_WithNoFailedBatchAsync(DatabaseProvider provider)
    {
        var ct = TestContext.Current.CancellationToken;
        var mine = await LedGuildAsync();
        var theirs = new Guild { Name = "First", OwnerId = PLAYER_ID, Level = 10, MaxMemberCount = 32, CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow };
        _db.Guilds.Add(theirs);
        await _db.SaveChangesAsync(ct);
        var log = new ErrorCount();
        using var queue = new WriteBehindQueue(_services.GetRequiredService<IServiceScopeFactory>(), log);

        using var scope = _services.CreateScope();
        var other = scope.ServiceProvider.GetRequiredService<GameDbContext>();
        await using var transaction = await other.Database.BeginTransactionAsync(ct);
        other.GuildLands.Add(new GuildLand { PlotId = 1, GuildId = theirs.Id, BoughtAt = DateTime.UtcNow, LastLoginAt = DateTime.UtcNow });
        await other.SaveChangesAsync(ct);

        queue.AddMarketBalance(PLAYER_ID, Guid.NewGuid(), 5, null); // another unit of the same batch: it is not lost with the claim
        var claim = Task.Run(() => ClaimAsync(queue, 1, mine), ct);
        await Task.WhenAny(claim, Task.Delay(TimeSpan.FromSeconds(2), ct)); // time to read and to wait at the insert
        claim.IsCompleted.Should().BeFalse($"{provider}: the claim waits for the other writer");
        await transaction.CommitAsync(ct);

#pragma warning disable VSTHRD003 // the claim is the test's own task
        await FluentActions.Awaiting(() => claim).Should().ThrowAsync<StorageConflictException>();
#pragma warning restore VSTHRD003
        log.Errors.Should().Be(0, "a lost race is not a failed batch");
        (await PlotsAsync()).Should().Equal((1u, theirs.Id));
        (await _db.MarketBalances.AsNoTracking().SumAsync(x => x.Yang, ct)).Should().Be(5);
    }

    /// <summary>The guild gets another owner; our player keeps his general's mark</summary>
    private async Task OwnedByAnotherAsync(uint guild)
    {
        var ct = TestContext.Current.CancellationToken;
        var other = await _db.Players.AsNoTracking().SingleAsync(x => x.Id == PLAYER_ID, ct);
        (other.Id, other.Name, other.Slot) = (2, "Owner" + guild, 1);
        _db.Players.Add(other);
        await _db.SaveChangesAsync(ct);
        await _db.Guilds.Where(x => x.Id == guild).ExecuteUpdateAsync(x => x.SetProperty(g => g.OwnerId, other.Id), ct);
    }

    [Fact]
    public async Task AGeneralWhoIsNotTheOwner_ClaimsNothingAsync()
    {
        var guild = await LedGuildAsync();
        await OwnedByAnotherAsync(guild);

        var claim = () => ClaimAsync(Queue, 1, guild);

        await claim.Should().ThrowAsync<StorageConflictException>();
        (await PlotsAsync()).Should().BeEmpty();
    }

    /// <summary>
    /// The batch has read before it claims (the session numbers), and on MySQL that read fixes what later plain reads see. Another writer
    /// gives the guild another owner in between: the claim must see it. Not on SQLite, whose transaction lets no other writer in
    /// </summary>
    [Theory]
    [InlineData(DatabaseProvider.MYSQL)]
    [InlineData(DatabaseProvider.POSTGRESQL)]
    public async Task AnOwnerChangedByAnotherWriterAfterTheFirstRead_ClaimsNothingAsync(DatabaseProvider provider)
    {
        var ct = TestContext.Current.CancellationToken;
        var guild = await LedGuildAsync();
        using var scope = _services.CreateScope();
        var batch = scope.ServiceProvider.GetRequiredService<GameDbContext>();
        await using var transaction = await batch.Database.BeginTransactionAsync(ct);
        (await batch.Guilds.CountAsync(x => x.Id == guild && x.OwnerId == PLAYER_ID, ct)).Should().Be(1, $"{provider}: the first read");

        await OwnedByAnotherAsync(guild);

        (await GuildLand.ClaimAsync(batch, 1, guild, PLAYER_ID, DateTime.UtcNow, ct)).Should().BeFalse();
    }

    private sealed class ErrorCount : ILogger<WriteBehindQueue>
    {
        private int _errors;
        public int Errors => _errors;
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel >= LogLevel.Error) Interlocked.Increment(ref _errors);
        }
    }

    [Fact]
    public async Task ADisbandedGuild_TakesItsPlotWithIt_AndItCanBeSoldAgainAsync()
    {
        var first = await LedGuildAsync();
        await ClaimAsync(Queue, 1, first);
        await _db.Guilds.Where(x => x.Id == first).ExecuteDeleteAsync(TestContext.Current.CancellationToken);

        (await PlotsAsync()).Should().BeEmpty();
        var gone = () => ClaimAsync(Queue, 1, first);
        await gone.Should().ThrowAsync<StorageConflictException>("the guild is gone");
        _db.ChangeTracker.Clear();
        await ClaimAsync(Queue, 1, await LedGuildAsync());
        (await PlotsAsync()).Should().ContainSingle();
    }
}
