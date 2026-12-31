using System.Data.Common;
using System.Globalization;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using NSubstitute;
using Game.Tests.Extensions;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Party;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Players;
using Pallasite.API.Game.World;
using Pallasite.API.Packets;
using Pallasite.Game;
using Pallasite.Game.Extensions;
using Pallasite.Game.PlayerUtils;
using Pallasite.Game.Persistence;
using Pallasite.Game.World;
using Pallasite.Game.World.Entities;

namespace Game.Tests;

/// <summary>Yang picked up in a party (docs/design/social/party-yang.md): equal parts, each a pick-up of its own, and never more or less than the pile</summary>
public partial class ItemDropPersistenceTests
{
    private const uint THIRD_PLAYER = 3;
    private PlayerEntity _third = null!;
    private PlayerEntity[] _members = [];

    /// <summary>Three members side by side who took part, each with 100 yang</summary>
    private async Task PartyOfThreeAsync()
    {
        await GetReadyToTradeAsync(100, 100);
        await AddPlayerRowAsync(THIRD_PLAYER, "Third");
        await _db.Players.Where(x => x.Id == THIRD_PLAYER).ExecuteUpdateAsync(x => x.SetProperty(p => p.Gold, 100u), TestContext.Current.CancellationToken);
        _third = ActivatorUtilities.CreateInstance<PlayerEntity>(_services,
            new PlayerData { Id = THIRD_PLAYER, Name = "Third", Empire = EEmpire.CHUNJO, Gold = 100 }, Substitute.For<IGameConnection>());
        _third.Map = _player.Map;
        (_third.PositionX, _third.PositionY) = (100, 400);
        _members = [_player, _other, _third];
        var party = new PartyData { LeaderId = PLAYER_ID, Members = [.. _members.Select(p => new PartyMember(p.Player.Id, p.Name))] };
        foreach (var p in _members) _world.GetPlayerByPid(p.Player.Id).Returns(p);
        foreach (var p in _members)
        {
            p.SetParty(party);
            p.TookPart();
        }

        await ClearLogAsync();
    }

    private uint[] Purses() => [.. _members.Select(p => p.GetPoint(EPoint.GOLD))];

    private async Task<uint[]> StoredPursesAsync()
    {
        await Queue.FlushAsync();
        return await _db.Players.AsNoTracking().Where(x => x.Id <= THIRD_PLAYER).OrderBy(x => x.Id).Select(x => x.Gold).ToArrayAsync(TestContext.Current.CancellationToken);
    }

    [Theory]
    [InlineData(1000u, 334u, 333u)]
    [InlineData(999u, 333u, 333u)]
    [InlineData(3u, 1u, 1u)]
    [InlineData(2u, 2u, 0u)] // nothing to divide: all of it is his
    public async Task PartyYang_IsSplitEqually_TheRestIsHisWhoPicksUp_WithALineForEachAsync(uint pile, uint his, uint each)
    {
        await PartyOfThreeAsync();

        await _player.PickupAsync(Ground(new ItemInstance { ItemId = 1 }, pile));

        Purses().Should().Equal(100 + his, 100 + each, 100 + each);
        (his + 2 * each).Should().Be(pile);
        (await StoredPursesAsync()).Should().Equal(Purses());
        var (_, yang) = await LogAsync();
        yang.Select(x => (x.PlayerId, x.Reason, x.Delta)).Should().BeEquivalentTo(
            new[] { (PLAYER_ID, his), (SECOND_PLAYER, each), (THIRD_PLAYER, each) }.Where(x => x.Item2 > 0)
                .Select(x => (x.Item1, R(MoveReason.YangPickedUp), (long)x.Item2)));
        _otherConnection.Received(each > 0 ? 1 : 0).Send(Arg.Is<CharacterPointChange>(c =>
            c.Type == (byte)EPoint.GOLD && c.Amount == (int)each && c.Value == (int)(100 + each) && c.Vid == _other.Vid));
    }

    [Theory]
    [InlineData("far")]
    [InlineData("dead")]
    [InlineData("map")]
    public async Task PartyYang_AMemberWhoIsNotThere_IsNotCountedAsync(string why)
    {
        await PartyOfThreeAsync();
        if (why == "far") _third.PositionX = _player.PositionX + PartyExperience.Range + 1000;
        else if (why == "dead") _third.Die();
        else _third.Map = Substitute.For<IMap>();

        await _player.PickupAsync(Ground(new ItemInstance { ItemId = 1 }, 1000));

        Purses().Should().Equal(600, 600, 100);
    }

    /// <summary>His purse would pass the limit, or a yang unit of his is in flight: his part is not lost</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PartyYang_ThePartOfAMemberWhoCannotTakeIt_GoesToWhoPicksUpAsync(bool full)
    {
        await PartyOfThreeAsync();
        var had = full ? (uint)YangLimit.Max - 1 : 100;
        _other.Player.Gold = had;
        if (!full) _other.BeginYang();

        await _player.PickupAsync(Ground(new ItemInstance { ItemId = 1 }, 1000));

        Purses().Should().Equal(100 + 667, had, 100 + 333);
        if (!full) _other.EndYang();
    }

    [Fact]
    public async Task PartyYang_WhoPicksUpWithAFullPurse_IsRefused_AndNobodyGainsAsync()
    {
        await PartyOfThreeAsync();
        _player.Player.Gold = (uint)YangLimit.Max - 1;
        var ground = Ground(new ItemInstance { ItemId = 1 }, 1000);

        await _player.PickupAsync(ground);

        Purses().Should().Equal((uint)YangLimit.Max - 1, 100, 100);
        ground.TryClaim().Should().BeTrue("the pile stays");
    }

    /// <summary>The limit is asked for his own part, not for the whole pile</summary>
    [Fact]
    public async Task PartyYang_WhoPicksUp_NeedsRoomForHisPartOnlyAsync()
    {
        await PartyOfThreeAsync();
        _player.Player.Gold = (uint)YangLimit.Max - 335;

        await _player.PickupAsync(Ground(new ItemInstance { ItemId = 1 }, 1000));

        Purses().Should().Equal((uint)YangLimit.Max - 1, 433, 433);
    }

    [Fact]
    public async Task PartyYang_WhenTheWriteIsRefused_NobodyHasIt_AndItIsOnTheGroundAsync()
    {
        await PartyOfThreeAsync();
        var ground = Ground(new ItemInstance { ItemId = 1 }, 1000);
        await FailOnAsync(FAIL_PLAYER_UPDATE);

        var pickup = () => _player.PickupAsync(ground);

        await pickup.Should().ThrowAsync<DeadLetterException>();
        Purses().Should().Equal(100, 100, 100);
        ground.TryClaim().Should().BeTrue("written to nobody");
        _player.Map!.DidNotReceive().DespawnEntity(ground);
        await StopFailingAsync();
        (await StoredPursesAsync()).Should().Equal(100, 100, 100);
        (await LogAsync()).Yang.Should().BeEmpty();
        _otherConnection.DidNotReceive().Send(Arg.Is<CharacterPointChange>(c => c.Type == (byte)EPoint.GOLD));
    }

    /// <summary>A yang unit of his own in flight: he waits for it, and then the pile is split as any other</summary>
    [Fact]
    public async Task PartyYang_WhoPicksUpWithAYangUnitInFlight_WaitsForItAsync()
    {
        await PartyOfThreeAsync();
        _player.BeginYang();

        var pickup = _player.PickupAsync(Ground(new ItemInstance { ItemId = 1 }, 900));
        pickup.IsCompleted.Should().BeFalse();
        Purses().Should().Equal(100, 100, 100);
        _player.EndYang();
        await pickup;

        Purses().Should().Equal(400, 400, 400);
        (await StoredPursesAsync()).Should().Equal(400, 400, 400);
    }

    /// <summary>The third hand picks up for him: the same shares, and on the ground what is refused</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PartyYang_TheThirdHand_SplitsAsAPickUpAsync(bool refused)
    {
        await PartyOfThreeAsync();
        var map = NewMap();
        _player.OverrideSpecialGains(default(SpecialGains) with { ThirdHand = true });
        if (refused) await FailOnAsync(FAIL_PLAYER_UPDATE);
        List<uint> fell = [];

        _player.TryTakeYangAtOnce(1000, fell.Add).Should().BeTrue();
        await SettleAllAsync(map);

        fell.Should().BeEquivalentTo(refused ? [334u, 333u, 333u] : Array.Empty<uint>());
        Purses().Should().Equal(refused ? [100, 100, 100] : [434, 433, 433]);
        await StopFailingAsync();
        (await StoredPursesAsync()).Should().Equal(Purses());
    }

    private const uint RICH = 5_000; // what the member of the cases below has: his share's write is known by the purse it makes

    /// <summary>The write that makes a purse one of <paramref name="purses"/> waits, and then is refused or goes through; every other write is untouched</summary>
    private Hold HoldShare(bool fail, params uint[] purses)
    {
        var hold = new Hold { Fail = fail };
        var update = WriteFailures.Matches("UPDATE", "Players");
        var values = purses.Select(x => x.ToString(CultureInfo.InvariantCulture)).ToHashSet();
        _writeFailures.When((DbCommand command) =>
        {
            if (!update(command) || !command.Parameters.Cast<DbParameter>().Any(p => values.Contains(Convert.ToString(p.Value, CultureInfo.InvariantCulture) ?? ""))) return false;
            hold.Started.TrySetResult();
            hold.Gate.Wait(WaitLimit);
            return hold.Fail;
        });
        return hold;
    }

    private async Task SettleAllAsync(Map map)
    {
        for (var i = 0; i < 400 && _members.Any(x => x.YangBusy); i++)
        {
            await Task.Delay(25, TestContext.Current.CancellationToken);
            Tick(map, TimeSpan.Zero);
        }

        _members.Should().OnlyContain(x => !x.YangBusy);
    }

    /// <summary>What a pick-up of 1000 of the three put on the ground: from the pile (the calls to the map) or from the third hand (its callback)</summary>
    private sealed record Taking(Task Done, List<uint> Fell);

    private Taking Take(bool thirdHand, Map ticks)
    {
        List<uint> fell = [];
        if (thirdHand)
        {
            _player.OverrideSpecialGains(default(SpecialGains) with { ThirdHand = true });
            _player.TryTakeYangAtOnce(1000, fell.Add).Should().BeTrue();
            return new Taking(SettleAllAsync(ticks), fell);
        }

        _player.Map!.When(x => x.AddGroundItem(Arg.Any<ItemInstance>(), Arg.Any<int>(), Arg.Any<int>(), Arg.Any<uint>(), Arg.Any<string?>(), Arg.Any<TimeSpan?>()))
            .Do(x => fell.Add(x.ArgAt<uint>(3)));
        return new Taking(_player.PickupAsync(Ground(new ItemInstance { ItemId = 1 }, 1000)), fell);
    }

    private async Task PartyWithARichMemberAsync()
    {
        await PartyOfThreeAsync();
        _other.Player.Gold = RICH;
        await _db.Players.Where(x => x.Id == SECOND_PLAYER).ExecuteUpdateAsync(x => x.SetProperty(p => p.Gold, RICH), TestContext.Current.CancellationToken);
    }

    /// <summary>
    /// His share waits for the database: a snapshot, a trade and another move of his yang do not write it, and nobody is drawn in. Then it is refused: it lies on the
    /// ground, the others keep theirs and stay in the game
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PartyYang_AMembersShareIsRefused_AfterHeWasBusyWithOtherThings_OnlyHeIsTouchedAsync(bool thirdHand)
    {
        await PartyWithARichMemberAsync();
        var hold = HoldShare(true, RICH + 333);

        var taking = Take(thirdHand, NewMap());
        await ReachedAsync(hold);
        _other.SavePlayerSnapshot();
        Trade.Start(_other, _third);
        _other.Trade.Should().BeNull("his yang is on its way");
        await _other.DropGoldAsync(10);
        hold.Gate.Set();
        await taking.Done;

        await StopFailingAsync();
        taking.Fell.Should().Equal(333);
        Purses().Should().Equal(434, RICH, 433);
        (await StoredPursesAsync()).Should().Equal(434, RICH, 433);
        _third.Connection.DidNotReceive().Close(Arg.Any<bool>());
        _connection.DidNotReceive().Close(Arg.Any<bool>());
    }

    /// <summary>Another selection of the character took his session (another core): his write is refused, nobody else's</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PartyYang_AMembersSessionIsReplaced_TheOthersKeepTheirsAndStayAsync(bool thirdHand)
    {
        await PartyWithARichMemberAsync();
        var sessions = _scope.ServiceProvider.GetRequiredService<IDbPlayerRepository>();
        _other.Dispose();
        _otherConnection = Substitute.For<IGameConnection>();
        _other = ActivatorUtilities.CreateInstance<PlayerEntity>(_services, new PlayerData { Id = SECOND_PLAYER, Name = "Other", Empire = EEmpire.CHUNJO, Gold = RICH },
            _otherConnection, await sessions.BeginSessionAsync(SECOND_PLAYER));
        (_other.Map, _other.PositionX, _other.PositionY) = (_player.Map, 400, 100);
        _world.GetPlayerByPid(SECOND_PLAYER).Returns(_other);
        _members[1] = _other;
        var party = new PartyData { LeaderId = PLAYER_ID, Members = [.. _members.Select(p => new PartyMember(p.Player.Id, p.Name))] };
        foreach (var p in _members)
        {
            p.SetParty(party);
            p.TookPart();
        }

        await sessions.BeginSessionAsync(SECOND_PLAYER); // this core does not know it yet

        var taking = Take(thirdHand, NewMap());
        await taking.Done;

        taking.Fell.Should().Equal(333);
        Purses().Should().Equal(434, RICH, 433);
        (await StoredPursesAsync()).Should().Equal(434, RICH, 433);
        _third.Connection.DidNotReceive().Close(Arg.Any<bool>());
        _connection.DidNotReceive().Close(Arg.Any<bool>());
        await _player.DropGoldAsync(4); // he goes on
        (await StoredPursesAsync()).Should().Equal(430, RICH, 433);
    }

    /// <summary>He logs out or warps while his share waits: his last save waits for the answer, and has the share only when it was written</summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task PartyYang_AMemberLeavesWhileHisShareWaits_HisLastSaveWaitsForItAsync(bool warp, bool refused)
    {
        await PartyWithARichMemberAsync();
        _world.GetMapHost(Arg.Any<int>(), Arg.Any<int>()).Returns(new CoreHost(System.Net.IPAddress.Loopback, 13001));
        var hold = HoldShare(refused, RICH + 333);

        var taking = Take(false, NewMap());
        await ReachedAsync(hold);
        if (warp) _other.Teleport(500, 500);
        var leaving = warp ? Warps.DoneAsync(_other) : _other.OnDespawnAsync();
        await Task.Delay(50, TestContext.Current.CancellationToken);
        leaving.IsCompleted.Should().BeFalse();
        hold.Gate.Set();
        await taking.Done;
        await leaving;

        await StopFailingAsync();
        taking.Fell.Should().BeEquivalentTo(refused ? [333u] : Array.Empty<uint>());
        (await StoredPursesAsync()).Should().Equal(434, refused ? RICH : RICH + 333, 433);
    }

    /// <summary>The share of the one who picks up is refused: it lies on the ground, and the others have theirs</summary>
    [Fact]
    public async Task PartyYang_TheShareOfWhoPicksUpIsRefused_TheOthersKeepTheirsAsync()
    {
        await PartyOfThreeAsync();
        HoldShare(true, 434).Gate.Set();

        var taking = Take(false, NewMap());

#pragma warning disable VSTHRD003 // the pick-up the test began
        var done = () => taking.Done;
#pragma warning restore VSTHRD003
        await done.Should().ThrowAsync<DeadLetterException>();
        await StopFailingAsync();
        taking.Fell.Should().Equal(334);
        (await StoredPursesAsync()).Should().Equal(100, 433, 433);
        _player.Map!.Received(1).DespawnEntity(Arg.Any<IGroundItem>());
    }

    /// <summary>What fails for one share is his alone: a put-down that throws leaves the next one to be put down, and the pile leaves the map all the same</summary>
    [Fact]
    public async Task PartyYang_APutDownThatThrows_LeavesTheOtherShares_AndThePileGoesAsync()
    {
        await PartyWithARichMemberAsync();
        HoldShare(true, 434, RICH + 333).Gate.Set();
        _player.Map!.When(x => x.AddGroundItem(Arg.Any<ItemInstance>(), Arg.Any<int>(), Arg.Any<int>(), 334, Arg.Any<string?>(), Arg.Any<TimeSpan?>()))
            .Do(_ => throw new InvalidOperationException("no room"));

        var taking = Take(false, NewMap());
#pragma warning disable VSTHRD003 // the pick-up the test began
        var done = () => taking.Done;
#pragma warning restore VSTHRD003
        await done.Should().ThrowAsync<DeadLetterException>();

        await StopFailingAsync();
        taking.Fell.Should().Contain(333);
        Purses().Should().Equal(100, RICH, 433);
        (await StoredPursesAsync()).Should().Equal(100, RICH, 433);
        _player.Map!.Received(1).DespawnEntity(Arg.Any<IGroundItem>());
    }

    /// <summary>A message that cannot be sent to one member: his share is written, and the refused one of another still falls</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PartyYang_AMessageThatThrows_ChangesNoShareAsync(bool thirdHand)
    {
        await PartyWithARichMemberAsync();
        _third.Connection.When(x => x.Send(Arg.Is<CharacterPointChange>(c => c.Type == (byte)EPoint.GOLD))).Do(_ => throw new InvalidOperationException("no connection"));
        HoldShare(true, RICH + 333).Gate.Set();

        var taking = Take(thirdHand, NewMap());
        await taking.Done;

        await StopFailingAsync();
        taking.Fell.Should().Equal(333);
        _members.Should().OnlyContain(x => !x.YangBusy);
        Purses().Should().Equal(434, RICH, 433);
        (await StoredPursesAsync()).Should().Equal(434, RICH, 433);
        if (!thirdHand) _player.Map!.Received(1).DespawnEntity(Arg.Any<IGroundItem>());
    }

    /// <summary>Two members pick two piles up in one tick, the first still on its way: both piles are in the purses, once</summary>
    [Fact]
    public async Task PartyYang_TwoPilesInOneTick_TheSumIsBothAsync()
    {
        await PartyOfThreeAsync();
        var hold = HoldShare(false, 434);

        var first = _player.PickupAsync(Ground(new ItemInstance { ItemId = 1 }, 1000));
        var second = _other.PickupAsync(Ground(new ItemInstance { ItemId = 1 }, 500, x: 300));
        await ReachedAsync(hold);
        hold.Gate.Set();
        await first;
        await second;

        Purses().Sum(x => x).Should().Be(300 + 1000 + 500);
        (await StoredPursesAsync()).Should().Equal(Purses());
        var (_, yang) = await LogAsync();
        yang.Where(x => x.Reason == R(MoveReason.YangPickedUp)).Sum(x => x.Delta).Should().Be(1500);
    }

    /// <summary>
    /// The time of the pile runs out, or its map copy closes, while a share waits: the pile leaves once, and taking it from the map again is nothing. The refused
    /// share lies on the ground of a map that goes on; a copy that closed takes nothing more
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PartyYang_ThePileIsGoneWhenTheAnswerComes_Async(bool closed)
    {
        await PartyWithARichMemberAsync();
        var map = NewMap();
        foreach (var p in _members) p.Map = map;
        map.AddGroundItem(new ItemInstance { ItemId = 1 }, 100, 100, 1000);
        Tick(map, TimeSpan.Zero);
        var pile = GroundItems(map).Single();
        pile.AddNearbyEntity(_third);
        _third.AddNearbyEntity(pile); // he sees it
        var hold = HoldShare(true, RICH + 333);

        var pickup = _player.PickupAsync(pile);
        await ReachedAsync(hold);
        if (closed)
        {
            map.Closing = true;
            map.EmptyForClosing();
            Tick(map, TimeSpan.Zero);
        }
        else
        {
            for (var i = 0; i < 12; i++) Tick(map, i == 0 ? GroundItem.Lifetime : TimeSpan.FromSeconds(1)); // it waits ten seconds for a claim
        }

        GroundItems(map).Should().BeEmpty();
        pile.Gone.Should().BeTrue();
        hold.Gate.Set();
        await pickup;
        Tick(map, TimeSpan.Zero);

        await StopFailingAsync();
        GroundItems(map).Select(x => x.Amount).Should().Equal(closed ? [] : [333u]);
        _third.Connection.Received(1).Send(Arg.Is<GroundItemRemove>(x => x.Vid == pile.Vid));
        Purses().Should().Equal(434, RICH, 433);
        (await StoredPursesAsync()).Should().Equal(434, RICH, 433);
    }

    /// <summary>The answer never came: his session ends, his share is not put down again, and the others are not touched</summary>
    [Fact]
    public async Task PartyYang_AnUnknownOutcome_IsHisAloneAsync()
    {
        await PartyOfThreeAsync();
        _other.BeginYang();
        _other.Player.Gold += 333;

        _other.SettleShare(333, new WriteOutcomeUnknownException("lost")).Should().BeFalse("nothing goes to the ground");

        _otherConnection.Received(1).Close(Arg.Any<bool>());
        _other.YangBusy.Should().BeFalse();
        _other.SavePlayerSnapshot();
        await _player.PickupAsync(Ground(new ItemInstance { ItemId = 1 }, 1000));
        Purses().Should().Equal([100 + 667, 433, 433], "he takes no share any more");
        (await StoredPursesAsync()).Should().Equal(767, 100, 433);
    }

    /// <summary>Alone, his yang is held in the same way: a snapshot waits for the answer</summary>
    [Fact]
    public async Task Yang_PickedUpAlone_IsHeldUntilTheAnswerAsync()
    {
        await GetReadyToTradeAsync(100);
        var hold = HoldShare(false, 1100);

        var pickup = _player.PickupAsync(Ground(new ItemInstance { ItemId = 1 }, 1000));
        await ReachedAsync(hold);
        _player.YangBusy.Should().BeTrue();
        _player.CanKeepTrade.Should().BeFalse();
        hold.Gate.Set();
        await pickup;

        _player.YangBusy.Should().BeFalse();
        (await DbGoldAsync()).Should().Be(1100);
    }
}
