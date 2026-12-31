using AwesomeAssertions;
using Pallasite.API.Core.Models;
using Pallasite.Game.Dungeons;
using Pallasite.Game.Persistence;
using Pallasite.Game.Quest;
using Xunit;

#pragma warning disable xUnit1026 // the provider of a theory is read by InitializeAsync (TestDatabases.CurrentProvider)

namespace Game.Tests;

/// <summary>DG-07: the two writes of a dungeon prize on the real player and the real write queue (SQLite)</summary>
public partial class ItemDropPersistenceTests
{
    private static readonly DungeonPrize CavePrize = new(2, 0, [new PrizeItem(VNUM)], 1_000);

    /// <summary>The quest of the prizes wired as the quest manager wires it: every change of its state is queued for the player</summary>
    private DungeonQuest NewDungeonQuest(Action<QuestState>? setup = null)
    {
        var quest = new DungeonQuest(new QuestState(PrizeBook.QuestId), _player);
        quest.State.Changed += changed => _player.SaveQuestState(changed.ToData());
        setup?.Invoke(quest.State);
        return quest;
    }

    [Fact]
    public async Task DungeonPrize_TheDatabaseRefusesTheClaim_TheCountStaysSaved_NothingIsGivenAsync()
    {
        var quest = NewDungeonQuest();
        (await quest.WinAsync("cave", CavePrize, 100, 5)).Should().Be((QuestRewardResult.Granted, true));
        await Queue.FlushAsync();
        var gold = await DbGoldAsync();
        await FailOnAsync(FAIL_INSERT);

        await quest.Awaiting(x => x.ClaimAsync(CavePrize.Yang, CavePrize.Draw(5))).Should().ThrowAsync<DeadLetterException>();
        await StopFailingAsync();
        await Queue.FlushAsync();

        var saved = (await SavedQuestsAsync()).Should().ContainSingle().Subject;
        saved.State.Should().Be("due.cave", "the count was written, the prize was not: it waits");
        saved.Flags.Should().BeEquivalentTo([new KeyValuePair<string, int>("day.cave", 100), new("n.cave", 1), new("seed", 5)]);
        (await DbGoldAsync()).Should().Be(gold);
        (await RowsAsync()).Should().BeEmpty();
    }

    [Fact]
    public async Task DungeonPrize_AfterANewStart_TheClaimGivesTheSameDrawOnce_AlsoWhenAskedTwiceAtOnceAsync()
    {
        // what the database holds after a stop between the count and the give (the test above): due, with its seed
        var quest = NewDungeonQuest(s =>
        {
            s.SetName("due.cave");
            s.SetFlag("day.cave", 100);
            s.SetFlag("n.cave", 1);
            s.SetFlag("seed", 5);
        });
        await Queue.FlushAsync();
        var gold = _player.Player.Gold;
        var draw = CavePrize.Draw(PrizeBook.SeedOf(quest.State));

        var both = await Task.WhenAll(quest.ClaimAsync(CavePrize.Yang, draw), quest.ClaimAsync(CavePrize.Yang, draw)); // the guard and the entry at once
        await Queue.FlushAsync();

        both.Count(r => r == QuestRewardResult.Granted).Should().Be(1, "once");
        both.Should().Contain(QuestRewardResult.WrongState);
        (await DbGoldAsync()).Should().Be(gold + CavePrize.Yang, "the yang of the prize, once");
        (await RowsAsync()).Should().HaveCount(draw.Count);
        (await quest.ClaimAsync(CavePrize.Yang, draw)).Should().Be(QuestRewardResult.WrongState, "nothing waits any more");
        var saved = (await SavedQuestsAsync()).Should().ContainSingle().Subject;
        saved.State.Should().Be("free");
        saved.Flags.Should().NotContain(f => f.Key == "seed");
    }
}
