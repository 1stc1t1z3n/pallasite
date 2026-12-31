using AwesomeAssertions;
using Microsoft.Extensions.Options;
using NSubstitute;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Features;
using Pallasite.API.Game.Types.Combat;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Monsters;
using Pallasite.Game.Extensions;
using Pallasite.Game.KingdomWar;
using Pallasite.Game.Periods;
using Pallasite.Game.World;
using Pallasite.Game.World.Entities;
using Pallasite.Tests;

namespace Game.Tests;

/// <summary>Which kills roll the drops of a period (docs/design/events/event-periods.md): the real kill, the real drop provider</summary>
public sealed class PeriodDropKillsTests : IDisposable
{
    private const uint Box = 101, Monster = 42, Stone = 44;

    private readonly TickWorld _tick = new(0, 1, firstPlayerId: 1, dice: FixedRandom.Lowest,
        items: new TickAllocationTests.Protos(new ItemData { Id = Box, Size = 1 }),
        settings: new Dictionary<string, string?>
        {
            // the clock of this world starts in 2000
            ["Game:Periods:Dates:feast:Start"] = "1999-01-01 00:00",
            ["Game:Periods:Dates:feast:End"] = "2099-01-01 00:00",
            ["Game:Periods:Drops:0:Period"] = "feast",
            ["Game:Periods:Drops:0:Item"] = "101",
            ["Game:Periods:Drops:0:Chance"] = "100",
        });

    public PeriodDropKillsTests() => _tick.Get<EventPeriods>()
        .Start(_tick.World, Substitute.For<IGameTimers>(), _tick.Get<IItemManager>());

    public void Dispose() => _tick.Dispose();

    private Map Field => (Map)_tick.World.GetMapAt(0, 0)!;

    private Map Copy => _tick.World.MakeCopy("test_map", 1)!;

    /// <summary>Kills a monster of that rank and experience there and counts the boxes on the ground</summary>
    private int BoxesOfAKill(Map map, uint vnum = Monster, EMonsterLevel rank = EMonsterLevel.PAWN, uint experience = 100,
        Action<MonsterEntity>? before = null)
    {
        var mob = map.SpawnMonster(vnum, 500, 500)!;
        (mob.Proto.Rank, mob.Proto.Experience) = ((byte)rank, experience);
        _tick.Tick();
        before?.Invoke(mob);

        mob.Damage(_tick.Players[0], EDamageType.NORMAL, int.MaxValue);
        _tick.Tick();

        mob.Dead.Should().BeTrue();
        return map.Entities.OfType<GroundItem>().Count(x => x.Item.ItemId == Box);
    }

    [Theory]
    [InlineData(Monster, EMonsterLevel.PAWN)]
    [InlineData(Monster, EMonsterLevel.BOSS)]
    [InlineData(Monster, EMonsterLevel.KING)]
    [InlineData(Stone, EMonsterLevel.PAWN)] // a metin stone
    public void EveryRankAndAStone_GiveTheBox(uint vnum, EMonsterLevel rank) =>
        BoxesOfAKill(Field, vnum, rank).Should().Be(1);

    /// <summary>One of the first calls of a fight is called, and pays as any monster</summary>
    [Fact]
    public void ACalledOneThatPays_GivesTheBox() => BoxesOfAKill(Field, before: m => m.Called = true).Should().Be(1);

    /// <summary>What <c>MonsterEntity</c> marks on the calls past the ones that pay, and on the second death of a risen one</summary>
    [Fact]
    public void ACalledOneThatGivesNothing_GivesNoBox() =>
        BoxesOfAKill(Field, before: m => (m.Called, m.NoKill, m.NoLoot) = (true, true, true)).Should().Be(0);

    [Fact]
    public void AMapWithoutDrops_GivesNoBox()
    {
        var map = Field;
        map.Rules = new WarGroundRules(new KingdomWarOptions { MonsterDrops = false });

        BoxesOfAKill(map).Should().Be(0);
    }

    /// <summary>Game:Drops:NothingWithoutExperience is about the field: a copy gives what it gives</summary>
    [Theory]
    [InlineData(false, false, 1)] // the setting off
    [InlineData(true, false, 0)]
    [InlineData(true, true, 1)]
    public void AMonsterOfNoExperience_FollowsTheSettingOfTheCommonDrops(bool setting, bool inACopy, int boxes)
    {
        _tick.Get<IOptions<GameOptions>>().Value.Drops.NothingWithoutExperience = setting;

        BoxesOfAKill(inACopy ? Copy : Field, experience: 0).Should().Be(boxes);
    }
}
