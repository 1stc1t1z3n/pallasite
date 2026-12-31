#pragma warning disable xUnit1026 // the provider of a theory is read by InitializeAsync (TestDatabases.CurrentProvider)
using AwesomeAssertions;
using Core.Persistence;
using Microsoft.EntityFrameworkCore;
using Pallasite.Game.Persistence;
using Pallasite.Game.Persistence.Entities.Guilds;
using Pallasite.Tests;
using Xunit;

namespace Game.Tests;

// CG-14: a building is put on a plot and paid in one write unit, which the database refuses when the plot no longer takes it
public partial class ItemDropPersistenceTests
{
    private async Task BuildAsync(uint guild, uint number, uint[] sameGroup, uint[] needed, uint plot = 1)
    {
        using var unit = Queue.BeginCommitUnit();
        Queue.ClaimGuildBuilding(PLAYER_ID, new GuildBuildingClaim(guild, plot, number, 100, 200, 90, rows =>
            !rows.Any(x => sameGroup.Contains(x.Number)) && (needed.Length == 0 || rows.Any(x => needed.Contains(x.Number)))), null);
        await unit.CommitAsync();
    }

    [Theory]
    [MemberData(nameof(TestDatabases.All), MemberType = typeof(TestDatabases))]
    public async Task ABuilding_NeedsThePlotAndTheHouse_AndAPlotHoldsOneOfAGroupAsync(DatabaseProvider provider)
    {
        var ct = TestContext.Current.CancellationToken;
        var guild = await LedGuildAsync();
        uint[] houses = [10, 11], smiths = [20];
        var house = () => BuildAsync(guild, 10, houses, []);
        var smith = () => BuildAsync(guild, 20, smiths, houses);

        await house.Should().ThrowAsync<StorageConflictException>("{0}: the guild has no plot", provider);
        await ClaimAsync(Queue, 1, guild);
        await smith.Should().ThrowAsync<StorageConflictException>("the house comes first");
        await house();
        Queue.AddMarketBalance(PLAYER_ID, Guid.NewGuid(), 5, null); // another unit of the same batch: it is not lost with a refused claim
        var again = () => BuildAsync(guild, 10, houses, []);
        await again.Should().ThrowAsync<StorageConflictException>();
        (await _db.MarketBalances.AsNoTracking().SumAsync(x => x.Yang, ct)).Should().Be(5);
        await smith();
        var other = () => BuildAsync(guild, 11, houses, []);
        await other.Should().ThrowAsync<StorageConflictException>("there is a house");
        await OwnedByAnotherAsync(guild);
        var late = () => BuildAsync(guild, 30, [], []);
        await late.Should().ThrowAsync<StorageConflictException>("he owns the guild no more");

        (await _db.GuildBuildings.AsNoTracking().OrderBy(x => x.Number).Select(x => x.Number).ToListAsync(ct)).Should().Equal(10u, 20u);
        await _db.Guilds.Where(x => x.Id == guild).ExecuteDeleteAsync(ct);
        (await _db.GuildBuildings.AsNoTracking().CountAsync(ct)).Should().Be(0, "the buildings go with the guild");
    }

    private async Task ChangeBuildingAsync(GuildBuildingChange change)
    {
        using var unit = Queue.BeginCommitUnit();
        Queue.ChangeGuildBuilding(PLAYER_ID, change, null);
        await unit.CommitAsync();
    }

    [Theory]
    [MemberData(nameof(TestDatabases.All), MemberType = typeof(TestDatabases))]
    public async Task AChangeOfABuildingsNumber_HoldsOnlyFromTheOldOne_AndTheSameChangeAgainHoldsWithoutASecondOneAsync(DatabaseProvider provider)
    {
        var ct = TestContext.Current.CancellationToken;
        var guild = await LedGuildAsync();
        await ClaimAsync(Queue, 1, guild);
        await BuildAsync(guild, 10, [], []);
        var row = await _db.GuildBuildings.AsNoTracking().Select(x => x.Id).SingleAsync(ct);
        var change = new GuildBuildingChange(guild, 1, row, 10, 11, 7);

        await ChangeBuildingAsync(change);
        await ChangeBuildingAsync(change); // the same write made again: its own mark is on the row
        var another = () => ChangeBuildingAsync(change with { Stamp = 8 });
        await another.Should().ThrowAsync<StorageConflictException>("{0}: the row has the old number no more", provider);
        await OwnedByAnotherAsync(guild);
        var late = () => ChangeBuildingAsync(new GuildBuildingChange(guild, 1, row, 11, 10, 9));
        await late.Should().ThrowAsync<StorageConflictException>("he owns the guild no more");

        (await _db.GuildBuildings.AsNoTracking().Select(x => x.Number).SingleAsync(ct)).Should().Be(11u);
    }
}
