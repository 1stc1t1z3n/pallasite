#pragma warning disable xUnit1026 // the provider of a theory is read by InitializeAsync (TestDatabases.CurrentProvider)
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.Game.Persistence;
using Pallasite.Game.Persistence.Entities.Guilds;
using Xunit;

namespace Game.Tests;

// CG-12: the refill of the guild's spirit is one write unit with the charge; its update is the check
public partial class ItemDropPersistenceTests
{
    private async Task<uint> GuildWithSpiritAsync(byte level, int? spirit)
    {
        var now = DateTime.UtcNow;
        var guild = new Guild { Name = "Spirited" + Guid.NewGuid().ToString("N")[..4], OwnerId = PLAYER_ID, Level = level, MaxMemberCount = 32, Spirit = spirit, CreatedAt = now, UpdatedAt = now };
        _db.Guilds.Add(guild);
        await _db.SaveChangesAsync(TestContext.Current.CancellationToken);
        return guild.Id;
    }

    private async Task<int?> SpiritOfAsync(uint guild)
    {
        _db.ChangeTracker.Clear();
        return await _db.Guilds.AsNoTracking().Where(x => x.Id == guild).Select(x => x.Spirit).SingleAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task AGuildSpiritRefill_AddsOnlyWhatFits_AndTheUnitThatDoesNotFitIsRefusedWholeAsync()
    {
        var guild = await GuildWithSpiritAsync(1, 100); // 400 at most: 300 missing
        using (var unit = Queue.BeginCommitUnit())
        {
            Queue.FillGuildSpirit(PLAYER_ID, guild, 200, null);
            await unit.CommitAsync();
        }

        (await SpiritOfAsync(guild)).Should().Be(300);

        var act = async () =>
        {
            using var unit = Queue.BeginCommitUnit();
            Queue.FillGuildSpirit(PLAYER_ID, guild, 101, null); // 100 are missing
            await unit.CommitAsync();
        };
        await act.Should().ThrowAsync<StorageConflictException>();
        (await SpiritOfAsync(guild)).Should().Be(300, "a refused refill adds nothing");
    }

    [Fact]
    public async Task AFullGuild_NeverSavedSpirit_RefusesTheRefill_AndALevelAboveTheStoredOneIsRespectedAsync()
    {
        var full = await GuildWithSpiritAsync(3, null); // 600, never saved: full
        var act = async () =>
        {
            using var unit = Queue.BeginCommitUnit();
            Queue.FillGuildSpirit(PLAYER_ID, full, 1, null);
            await unit.CommitAsync();
        };
        await act.Should().ThrowAsync<StorageConflictException>();
        (await SpiritOfAsync(full)).Should().BeNull();

        var low = await GuildWithSpiritAsync(3, 0); // 600 missing
        using (var unit = Queue.BeginCommitUnit())
        {
            Queue.FillGuildSpirit(PLAYER_ID, low, 600, null);
            await unit.CommitAsync();
        }

        (await SpiritOfAsync(low)).Should().Be(600);
    }

    [Fact]
    public async Task TwoRefillsAtOnce_WithRoomForOne_OnlyOneIsWrittenAsync()
    {
        var guild = await GuildWithSpiritAsync(1, 100); // 300 missing
        async Task<bool> RefillAsync()
        {
            try
            {
                using var unit = Queue.BeginCommitUnit();
                Queue.FillGuildSpirit(PLAYER_ID, guild, 300, null);
                await unit.CommitAsync();
                return true;
            }
            catch (StorageConflictException)
            {
                return false;
            }
        }

        var results = await Task.WhenAll(RefillAsync(), RefillAsync());
        results.Count(x => x).Should().Be(1, "both paying for the same missing spirit would overshoot");
        (await SpiritOfAsync(guild)).Should().Be(400);
    }

    [Fact]
    public async Task AUnitThatOnlyChecksTheMarket_KeepsItsEarlyReturn_NothingToWriteMeansNoCheckAsync()
    {
        await MarketSceneAsync();
        await AddListingRowsAsync(1, 0);
        var row = (await ListingsAsync()).Single();
        var repo = _scope.ServiceProvider.GetRequiredService<IMarketRepository>();
        (await repo.TryHoldAsync(row.Number, Guid.NewGuid(), MarketHoldKind.Withdraw, STORAGE_ACCOUNT, 60)).Should().NotBeNull();

        using (var unit = Queue.BeginCommitUnit())
        {
            Queue.ExpectMarketHold(PLAYER_ID, row.Number, Guid.NewGuid(), null); // not the holder, and nothing else in the unit
            await unit.CommitAsync(); // nothing to write: not asked, not refused (the refill of the spirit is the one check that is a write)
        }

        (await ListingsAsync()).Should().ContainSingle();
    }
}
