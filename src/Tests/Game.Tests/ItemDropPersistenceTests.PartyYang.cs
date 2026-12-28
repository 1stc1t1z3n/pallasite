using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using NSubstitute;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Party;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Players;
using Pallasite.API.Packets;
using Pallasite.Game;
using Pallasite.Game.Extensions;
using Pallasite.Game.Persistence;
using Pallasite.Game.World.Entities;

namespace Game.Tests;

/// <summary>Yang picked up in a party (docs/design/party-yang.md): equal parts in one write, and never more or less than the pile</summary>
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
        else _third.Map = Substitute.For<Pallasite.API.Game.World.IMap>();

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

    /// <summary>The third hand picks up for him: the same shares, and all of them back when the write is refused</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PartyYang_TheThirdHand_SplitsAsAPickUpAsync(bool refused)
    {
        await PartyOfThreeAsync();
        var map = NewMap();
        _player.OverrideSpecialGains(default(SpecialGains) with { ThirdHand = true });
        if (refused) await FailOnAsync(FAIL_PLAYER_UPDATE);
        var fell = 0;

        _player.TryTakeYangAtOnce(1000, () => fell++).Should().BeTrue();
        await SettleYangAsync(map);

        fell.Should().Be(refused ? 1 : 0);
        Purses().Should().Equal(refused ? [100, 100, 100] : [434, 433, 433]);
        await StopFailingAsync();
        (await StoredPursesAsync()).Should().Equal(Purses());
    }
}
