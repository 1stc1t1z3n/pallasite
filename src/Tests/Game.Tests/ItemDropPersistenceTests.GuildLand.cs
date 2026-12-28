#pragma warning disable CA2025 // every claim is awaited before the second queue goes
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Pallasite.Game.Persistence;
using Pallasite.Game.Persistence.Entities.Guilds;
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
