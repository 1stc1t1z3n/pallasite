using AwesomeAssertions;
using Pallasite.Game.Dungeons;
using Pallasite.Game.Quest;
using Xunit;

namespace Game.Tests;

/// <summary>One cave with a guard in each kingdom: a prize won at one guard counts at the others, in the same day</summary>
public partial class ItemDropPersistenceTests
{
    [Fact]
    public async Task DungeonPrize_WonAtOneGuard_CountsAtTheOtherGuardsOfTheCaveAsync()
    {
        var prize = new DungeonPrize(1, 0, [new PrizeItem(VNUM)], 1_000, CountsAs: "cave");
        var quest = NewDungeonQuest();

        (await quest.WinAsync("cave_chunjo", prize, 100, 5)).Should().Be((QuestRewardResult.Granted, true));
        await quest.ClaimAsync(prize.Yang, prize.Draw(5));
        (await quest.WinAsync("cave_jinno", prize, 100, 6)).Should().Be((QuestRewardResult.Granted, false), "the prize of the day was given at the other guard: the experience alone");
        (await quest.WinAsync("cave_jinno", prize, 101, 7)).Should().Be((QuestRewardResult.Granted, true), "and the next day it counts again");
    }

    [Fact]
    public async Task DungeonPrize_OfFilesWithNoSharedName_CountsByTheirOwnIdAsBeforeAsync()
    {
        var prize = new DungeonPrize(1, 0, [new PrizeItem(VNUM)], 1_000);
        var quest = NewDungeonQuest();

        (await quest.WinAsync("cave_chunjo", prize, 100, 5)).Should().Be((QuestRewardResult.Granted, true));
        await quest.ClaimAsync(prize.Yang, prize.Draw(5));
        (await quest.WinAsync("cave_jinno", prize, 100, 6)).Should().Be((QuestRewardResult.Granted, true), "another id, another count");
    }
}
