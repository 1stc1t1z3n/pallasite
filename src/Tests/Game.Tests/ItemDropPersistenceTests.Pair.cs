#pragma warning disable xUnit1026 // the provider of a theory is read by InitializeAsync (TestDatabases.CurrentProvider)
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Pallasite.Game.Persistence;
using Pallasite.Game.Persistence.Entities;
using Xunit;

namespace Game.Tests;

// CG-10 (M3): a change of a pair is a conditional operation of a write unit; its checks run in the batch's transaction, before anything of the unit is written
public partial class ItemDropPersistenceTests
{
    private static readonly DateTime PairNow = new(2026, 12, 26, 12, 0, 0, DateTimeKind.Utc);

    private async Task ChangePairAsync(PairChangeKind kind, uint first, uint second)
    {
        using var unit = Queue.BeginCommitUnit();
        Queue.ChangePair(first, kind, first, second, PairNow, null);
        await unit.CommitAsync();
    }

    private Task<List<Marriage>> PairRowsAsync()
    {
        _db.ChangeTracker.Clear();
        return _db.Marriages.AsNoTracking().ToListAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task AnEngagement_WritesTheRow_AWedding_MakesItMarried_ADivorce_RemovesItAsync()
    {
        await AddPlayerRowAsync(OTHER_PLAYER, "Other");
        await ChangePairAsync(PairChangeKind.Engage, OTHER_PLAYER, PLAYER_ID); // given in any order
        var row = (await PairRowsAsync()).Should().ContainSingle().Subject;
        (row.LowPlayerId, row.HighPlayerId, row.State, row.EngagedAt).Should().Be((Math.Min(PLAYER_ID, OTHER_PLAYER), Math.Max(PLAYER_ID, OTHER_PLAYER), MarriageState.Engaged, PairNow));

        await ChangePairAsync(PairChangeKind.Marry, PLAYER_ID, OTHER_PLAYER);
        (await PairRowsAsync()).Single().State.Should().Be(MarriageState.Married);

        await ChangePairAsync(PairChangeKind.Divorce, PLAYER_ID, OTHER_PLAYER);
        (await PairRowsAsync()).Should().BeEmpty();
    }

    [Fact]
    public async Task TheSamePairEngagedTwice_OrOneOfThemWithAThird_IsRefused_AndTheRefusedUnitWritesNothingAsync()
    {
        await AddPlayerRowAsync(OTHER_PLAYER, "Other");
        await AddPlayerRowAsync(3, "Third");
        await ChangePairAsync(PairChangeKind.Engage, PLAYER_ID, OTHER_PLAYER);

        var again = async () => await ChangePairAsync(PairChangeKind.Engage, PLAYER_ID, OTHER_PLAYER);
        await again.Should().ThrowAsync<StorageConflictException>();

        // the third with a character in a row: from either column
        var cross = async () => await ChangePairAsync(PairChangeKind.Engage, 3, OTHER_PLAYER);
        await cross.Should().ThrowAsync<StorageConflictException>();
        (await PairRowsAsync()).Should().ContainSingle();

        // a unit that carries an item with it is refused whole: the item is not written
        var item = new Pallasite.API.Core.Models.ItemInstance { Id = Guid.NewGuid(), ItemId = VNUM, Count = 1, PlayerId = PLAYER_ID, Window = Pallasite.API.Game.Types.Items.WindowType.INVENTORY, Position = 9 };
        var act = async () =>
        {
            using var unit = Queue.BeginCommitUnit();
            Queue.SaveItem(item, null);
            Queue.ChangePair(PLAYER_ID, PairChangeKind.Engage, PLAYER_ID, 3, PairNow, null);
            await unit.CommitAsync();
        };
        await act.Should().ThrowAsync<StorageConflictException>();
        (await RowsAsync()).Should().NotContain(x => x.Id == item.Id, "a unit the table did not allow wrote nothing of its own either");
    }

    [Fact]
    public async Task AWedding_OfAPairThatIsNotEngaged_AndADivorce_OfNobody_AreRefusedAsync()
    {
        await AddPlayerRowAsync(OTHER_PLAYER, "Other");
        var none = async () => await ChangePairAsync(PairChangeKind.Marry, PLAYER_ID, OTHER_PLAYER);
        await none.Should().ThrowAsync<StorageConflictException>();
        var nobody = async () => await ChangePairAsync(PairChangeKind.Divorce, PLAYER_ID, OTHER_PLAYER);
        await nobody.Should().ThrowAsync<StorageConflictException>();

        await ChangePairAsync(PairChangeKind.Engage, PLAYER_ID, OTHER_PLAYER);
        await ChangePairAsync(PairChangeKind.Marry, PLAYER_ID, OTHER_PLAYER);
        var twice = async () => await ChangePairAsync(PairChangeKind.Marry, PLAYER_ID, OTHER_PLAYER);
        await twice.Should().ThrowAsync<StorageConflictException>();
    }

    [Fact]
    public async Task TwoEngagementsOfTheSameCharacterInOneBatch_OnlyTheFirstIsWrittenAsync()
    {
        await AddPlayerRowAsync(OTHER_PLAYER, "Other");
        await AddPlayerRowAsync(3, "Third");
        async Task<bool> EngageAsync(uint with)
        {
            try
            {
                await ChangePairAsync(PairChangeKind.Engage, PLAYER_ID, with);
                return true;
            }
            catch (StorageConflictException)
            {
                return false;
            }
        }

        var results = await Task.WhenAll(EngageAsync(OTHER_PLAYER), EngageAsync(3));
        results.Count(x => x).Should().Be(1, "a character is in one row at most, in one batch too");
        (await PairRowsAsync()).Should().ContainSingle();
    }
}
