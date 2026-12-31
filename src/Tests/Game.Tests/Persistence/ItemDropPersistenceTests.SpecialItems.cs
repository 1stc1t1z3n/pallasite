using AwesomeAssertions;
using CsCheck;
using Core.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Packets.Exchange;
using Game.Tests.Extensions;
using Pallasite.API.Game.Party;
using Pallasite.API.Game.World;
using Pallasite.Game.Persistence;
using Pallasite.Game.Persistence.Entities;
using Pallasite.Game.Quest;
using Pallasite.Game.World;
using Pallasite.Game.World.Entities;
using Pallasite.Tests;
using Xunit;
using Microsoft.Extensions.Options;
using Pallasite.Game;
using Pallasite.Game.Extensions;
using Pallasite.API.Packets;

namespace Game.Tests;

// The two special equipment places (docs/design/items/special-slots.md): where an item goes, what is refused, the bonuses, and the time
public partial class ItemDropPersistenceTests
{
    private ItemInstance? Special(int place) => _player.Inventory.EquipmentWindow.GetItem(place == 1 ? EquipmentSlot.UNIQUE1 : EquipmentSlot.UNIQUE2);

    private bool Said(Text text, params object[] args) => SentTo<ChatOutcoming>(_player).Any(x => x.Message == text.Format(_player.Language, args));

    /// <summary>Both places are equal: the first is taken first, then the second, and a third swaps with the second, which goes back to the bag</summary>
    [Fact]
    public async Task TheSpecialPlaces_AreFilledInOrder_AndAThirdSwapsWithTheSecond()
    {
        Spawned();
        var (a, b, c) = (await GiveAsync(RING_A), await GiveAsync(RING_B), await GiveAsync(ALIGNMENT_RING));

        await UseAsync(a);
        await UseAsync(b);
        Special(1).Should().BeSameAs(a);
        Special(2).Should().BeSameAs(b);

        await UseAsync(c);

        Special(1).Should().BeSameAs(a);
        Special(2).Should().BeSameAs(c);
        _player.Inventory.Items.Should().Contain(b).And.NotContain(c);
        (await RowAsync(c)).Position.Should().Be((uint)_player.Inventory.EquipmentWindow.GetWearPosition(_itemManager, ALIGNMENT_RING));
    }

    /// <summary>The bonus of a worn special item counts, and goes when it is taken off; the items the code looks for by number are found while worn</summary>
    [Fact]
    public async Task AWornSpecialItem_GivesItsBonus_AndIsFoundByItsNumber()
    {
        Spawned();
        var ring = await GiveAsync(RING_A);
        var alignment = await GiveAsync(ALIGNMENT_RING);

        await UseAsync(ring);
        await UseAsync(alignment);

        _player.GetBonus(EApplyType.EXP_DOUBLE_BONUS).Should().Be(50 + 20);
        _player.HasUniqueItemEquipped(ALIGNMENT_RING).Should().BeTrue();
        _player.HasUniqueItemEquipped(RING_B).Should().BeFalse();

        await UseAsync(ring); // used from the body: taken off
        _player.GetBonus(EApplyType.EXP_DOUBLE_BONUS).Should().Be(20);
        _player.HasUniqueItemEquipped(ALIGNMENT_RING).Should().BeTrue();
    }

    [Fact]
    public async Task TheSameItem_AndTheSameKind_AreRefused_ButNotAnotherKind()
    {
        Spawned();
        var options = _services.GetRequiredService<IOptions<GameOptions>>().Value.Special;
        options.Kinds = [new SpecialKind { Name = "rings", Items = [RING_A, RING_B] }];
        var (a, a2, b, other) = (await GiveAsync(RING_A), await GiveAsync(RING_A), await GiveAsync(RING_B), await GiveAsync(ALIGNMENT_RING));

        await UseAsync(a);
        await UseAsync(a2);
        Special(2).Should().BeNull("the same item twice");
        Said(Texts.Items.SpecialSame).Should().BeTrue();

        await UseAsync(b);
        Special(2).Should().BeNull("the same kind");
        Said(Texts.Items.SpecialSameKind).Should().BeTrue();

        await UseAsync(other);
        Special(2).Should().BeSameAs(other);
    }

    [Fact]
    public async Task APutOn_RightAfterAnAttack_IsRefused_AndATakeOffIsNot()
    {
        Spawned();
        var (a, b) = (await GiveAsync(RING_A), await GiveAsync(RING_B));
        await UseAsync(a);

        _player.NoteAttack();
        await UseAsync(b);
        Special(2).Should().BeNull();
        Said(Texts.Items.SpecialNotAfterAttack).Should().BeTrue();

        await UseAsync(a); // taken off
        Special(1).Should().BeNull();
    }

    /// <summary>The mark of the special place with no special type (the old items of the data, a potion) is not worn</summary>
    [Fact]
    public async Task TheMarkWithoutTheType_IsNotWorn()
    {
        Spawned();
        var junk = await GiveAsync(RING_NO_TYPE);

        await UseAsync(junk);

        Special(1).Should().BeNull();
        _player.Inventory.Items.Should().Contain(junk);
    }

    /// <summary>
    /// The wearing clock: only a worn item counts, a minute at every 60 seconds, the client is told once a minute and the player five minutes before; at 0 the row
    /// is deleted and the item leaves the slot, with a line
    /// </summary>
    [Fact]
    public async Task TheWearingClock_CountsOnlyWhileWorn_WarnsAndEnds()
    {
        var map = Spawned();
        var worn = await GiveAsync(RING_A);
        var kept = await GiveAsync(RING_B);
        worn.Sockets[2] = kept.Sockets[2] = 2;
        await UseAsync(worn);

        Tick(map, TimeSpan.FromSeconds(60));
        worn.Sockets[2].Should().Be(1);
        kept.Sockets[2].Should().Be(2, "in the bag it does not count");
        Said(Texts.Items.SpecialAboutToEnd, "Ring", 1).Should().BeTrue();

        Tick(map, TimeSpan.FromSeconds(60));
        await ExpiryAsync();
        (await RowsAsync()).Should().NotContain(x => x.Id == worn.Id);
        Tick(map, TimeSpan.Zero);
        Special(1).Should().BeNull();
        _player.GetBonus(EApplyType.EXP_DOUBLE_BONUS).Should().Be(0, "the effect goes with it");
        Said(Texts.Items.SpecialEnded, "Ring").Should().BeTrue();
    }

    /// <summary>The seconds of the running minute and the minutes are saved with the item at an interval, and when it is taken off</summary>
    [Fact]
    public async Task TheWearingClock_IsSaved_WhenTheItemIsTakenOff_AndAtAnInterval()
    {
        var map = Spawned();
        var ring = await GiveAsync(RING_A);
        ring.Sockets[2] = 9;
        await UseAsync(ring);

        Tick(map, TimeSpan.FromSeconds(90));
        _player.SaveWornTimes(); // what a logout does
        var row = await RowAsync(ring);
        (row.Socket1, row.Socket2).Should().Be((30, 8), "8 minutes and 30 seconds of the ninth");
    }

    /// <summary>The real-time clock counts in the bag too: its end is written at the first look and the item goes past it</summary>
    [Fact]
    public async Task TheRealTimeClock_CountsInTheBag_AndEnds()
    {
        var map = Spawned();
        var ring = await GiveAsync(RING_REAL);

        Tick(map, TimeSpan.FromSeconds(1));
        ring.Sockets[2].Should().Be((int)UnixNow + 120, "an item made before the end was written at creation gets it at the first look: its seconds from now");

        Tick(map, TimeSpan.FromSeconds(120));
        _player.Inventory.Items.Should().Contain(ring, "its last second");
        Tick(map, TimeSpan.FromSeconds(1));
        await ExpiryAsync();
        (await RowsAsync()).Should().NotContain(x => x.Id == ring.Id);
        Tick(map, TimeSpan.Zero);
        _player.Inventory.Items.Should().NotContain(ring);
    }

    /// <summary>What the two worn items give is worked out when the equipment changes: wearing adds it, taking off removes it, with no work on a kill</summary>
    [Fact]
    public async Task TheGainsOfTheWornItems_AreWorkedOutAtTheChangeOfTheEquipment()
    {
        Spawned();
        _services.GetRequiredService<IOptions<GameOptions>>().Value.Special.Kinds =
        [
            new SpecialKind { Name = "shoes", Items = [RING_A], Effect = "MoveSpeed", Percent = 30 },
            new SpecialKind { Name = "hand", Items = [RING_B], Effect = "ThirdHand" },
        ];
        var before = _player.MovementSpeed;
        var (a, b) = (await GiveAsync(RING_A), await GiveAsync(RING_B));

        await UseAsync(a);
        await UseAsync(b);
        ((IHasSpecialGains)_player).SpecialGains.Should().Be(default(SpecialGains).With(SpecialItemEffect.MoveSpeed, 30).With(SpecialItemEffect.ThirdHand, 0));
        _player.MovementSpeed.Should().Be((byte)(before + 30));

        await UseAsync(a); // taken off
        ((IHasSpecialGains)_player).SpecialGains.Should().Be(default(SpecialGains).With(SpecialItemEffect.ThirdHand, 0));
        _player.MovementSpeed.Should().Be(before);
    }

    /// <summary>The third hand: the pile goes to the purse at once; without it, or with a purse that cannot take it, the pile stays for the ground</summary>
    [Fact]
    public async Task TheThirdHand_TakesTheYangAtOnce_ExceptWhereItDoesNotFit()
    {
        var map = Spawned();
        _services.GetRequiredService<IOptions<GameOptions>>().Value.Special.Kinds = [new SpecialKind { Name = "hand", Items = [RING_A], Effect = "ThirdHand" }];
        _player.SetPoint(EPoint.GOLD, 1000);
        _player.TryTakeYangAtOnce(50).Should().BeFalse("not worn");

        await UseAsync(await GiveAsync(RING_A));
        _player.TryTakeYangAtOnce(50).Should().BeTrue();
        _player.GetPoint(EPoint.GOLD).Should().Be(1050);
        _player.YangInFlight.Should().Be(1, "a yang unit is open until the commit answers: a logout waits for it");
        await SettleYangAsync(map);
        (await DbGoldAsync()).Should().Be(1050, "written");

        _player.SetPoint(EPoint.GOLD, uint.MaxValue - 10);
        _player.TryTakeYangAtOnce(50).Should().BeFalse("it does not fit");
        _player.GetPoint(EPoint.GOLD).Should().Be(uint.MaxValue - 10);
    }

    private async Task SettleYangAsync(Map map)
    {
        for (var i = 0; i < 400 && _player.YangInFlight > 0; i++)
        {
            await Task.Delay(25, TestContext.Current.CancellationToken);
            Tick(map, TimeSpan.Zero); // what comes after the commit is posted to the tick
        }

        _player.YangInFlight.Should().Be(0);
    }

    /// <summary>The third hand with a write the database refuses: the yang is taken back, the piles fall to the ground (the callback runs on the tick), nothing is kept</summary>
    [Fact]
    public async Task TheThirdHand_WhenTheWriteIsRefused_GivesTheYangBackToTheGround()
    {
        var map = Spawned();
        _services.GetRequiredService<IOptions<GameOptions>>().Value.Special.Kinds = [new SpecialKind { Name = "hand", Items = [RING_A], Effect = "ThirdHand" }];
        _player.SetPoint(EPoint.GOLD, 1000);
        (await DbGoldAsync()).Should().Be(1000);
        await UseAsync(await GiveAsync(RING_A));
        await FailOnAsync(FAIL_PLAYER_UPDATE);
        var fell = 0;

        _player.TryTakeYangAtOnce(50, _ => fell++).Should().BeTrue();
        await SettleYangAsync(map);

        fell.Should().Be(1, "the callback of the refusal ran once");
        _player.GetPoint(EPoint.GOLD).Should().Be(1000, "taken back");
        (await DbGoldAsync()).Should().Be(1000);
    }

    /// <summary>A worn item whose time ran out while a write was in flight is not given a new time: the end is tried again at the next second</summary>
    [Fact]
    public async Task AnEndingItem_ThatWasBusy_IsEndedAtTheNextSecond()
    {
        var map = Spawned();
        var ring = await GiveAsync(RING_A);
        ring.Sockets[2] = 1;
        await UseAsync(ring);
        _player.Bag.Mark(ring); // a write in flight

        Tick(map, TimeSpan.FromSeconds(60));
        Tick(map, TimeSpan.FromSeconds(2));
        ring.Sockets[2].Should().Be(PlayerEntity.EndedMark, "the time stays at its end (never 0: a later session would read 0 as never written)");
        Special(1).Should().BeSameAs(ring);

        _player.Bag.Unmark(ring);
        Tick(map, TimeSpan.FromSeconds(1));
        await ExpiryAsync();
        (await RowsAsync()).Should().NotContain(x => x.Id == ring.Id);
        Said(Texts.Items.SpecialEnded, "Ring").Should().BeTrue();
    }

    /// <summary>An ended item is saved with the mark, not 0; a bag item that carries the mark in a new session is ended at once</summary>
    [Fact]
    public async Task AnEndedItem_IsNeverSavedAsZero_AndIsEndedInAnyLaterSession()
    {
        var map = Spawned();
        var ring = await GiveAsync(RING_A);
        ring.Sockets[2] = 1;
        await UseAsync(ring);
        _player.Bag.Mark(ring); // busy at the very minute of its end

        Tick(map, TimeSpan.FromSeconds(60));
        _player.Bag.Unmark(ring);
        await _player.SavePlayerCommittedAsync();
        _player.SaveWornTimes();
        (await RowAsync(ring)).Socket2.Should().BeLessThan(0, "a save at that moment never writes 0");

        // a later session reads the row: the mark means ended, so it is held and it goes at the next second wherever it is
        var again = await GiveAsync(RING_B);
        again.Sockets[2] = PlayerEntity.EndedMark;
        _player.IsExpired(again).Should().BeTrue();
        Tick(map, TimeSpan.FromSeconds(1));
        await ExpiryAsync();
        (await RowsAsync()).Should().NotContain(x => x.Id == again.Id);
    }

    /// <summary>In the swap with a worn item, the one that would come out is held like every item: busy, it stays and nothing moves</summary>
    [Fact]
    public async Task TheSwap_RefusesAWornItemThatIsBusy()
    {
        Spawned();
        var (a, b, c) = (await GiveAsync(RING_A), await GiveAsync(RING_B), await GiveAsync(ALIGNMENT_RING));
        await UseAsync(a);
        await UseAsync(b);
        _player.Bag.Mark(b);

        await UseAsync(c);

        Special(2).Should().BeSameAs(b);
        _player.Inventory.Items.Should().Contain(c);
        _player.Bag.Unmark(b);
    }

    /// <summary>The leader's book: its points count when the leader who wears it shares the kill; a book on a member, or a leader who does not share, adds nothing</summary>
    [Fact]
    public async Task TheLeadersBook_CountsOnlyForTheLeaderWhoSharesTheKill()
    {
        Spawned();
        _services.GetRequiredService<IOptions<GameOptions>>().Value.Special.Kinds = [new SpecialKind { Name = "book", Items = [RING_A], Effect = "LeaderBook", Percent = 30 }];
        await UseAsync(await GiveAsync(RING_A));
        var party = new PartyData { LeaderId = _player.Player.Id, Members = [new PartyMember(_player.Player.Id, _player.Name)] };
        var near = new PlayerEntity?[] { _player };

        Entity.LeaderBookPoints(near, 1, party).Should().Be(30);
        Entity.LeaderBookPoints(near, 1, new PartyData { LeaderId = _player.Player.Id + 1, Members = party.Members }).Should().Be(0, "he wears it but is not the leader");
        Entity.LeaderBookPoints(near, 0, party).Should().Be(0, "the leader is not among those who share");
        Entity.LeaderBookPoints(near, 1, null).Should().Be(0, "no party");
    }
}
