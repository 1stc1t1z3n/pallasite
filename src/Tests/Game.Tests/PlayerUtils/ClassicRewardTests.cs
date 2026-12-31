using System.Collections.Immutable;
using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.Game.Services;
using Pallasite.Game.World;
using Pallasite.API.Game.Party;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Combat;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.World;
using Pallasite.Game.World.Entities;
using Pallasite.Tests;

namespace Game.Tests;

/// <summary>
/// Who gets what from a monster several players hurt, as the classic game: the experience (the one with the most damage, a
/// party counting as one, takes a fifth first), the drops and the alignment (docs/design/combat/damage-split.md). Every scenario has two
/// or more attackers; the monster is level 10 with 100 experience and the players are level 10 (the whole share).
/// </summary>
public class ClassicRewardTests
{
    /// <summary>A drop provider that makes the items given (ids) every time, and no yang</summary>
    private static Action<IServiceCollection> Drops(params uint[] ids) => services =>
    {
        var drops = Substitute.For<IDropProvider>();
        drops.CalculateDropPercentages(Arg.Any<IPlayerEntity>(), Arg.Any<MonsterEntity>()).Returns((100, 100, 100));
        ImmutableArray<ItemInstance> none = [];
        drops.CalculateCommonDropItems(Arg.Any<IPlayerEntity>(), Arg.Any<MonsterEntity>(), Arg.Any<int>(), Arg.Any<int>(), Arg.Any<int>()).Returns(none);
        drops.CalculateDropItemGroupItems(Arg.Any<MonsterEntity>(), Arg.Any<int>(), Arg.Any<int>(), Arg.Any<int>()).Returns(none);
        drops.CalculateMobDropItemGroupItems(Arg.Any<IPlayerEntity>(), Arg.Any<MonsterEntity>(), Arg.Any<int>(), Arg.Any<int>()).Returns(none);
        drops.CalculateLevelDropItems(Arg.Any<IPlayerEntity>(), Arg.Any<MonsterEntity>(), Arg.Any<int>(), Arg.Any<int>()).Returns(none);
        drops.CalculateEtcDropItems(Arg.Any<MonsterEntity>(), Arg.Any<int>(), Arg.Any<int>(), Arg.Any<int>())
            .Returns(ids.Select(id => new ItemInstance { ItemId = id, Count = 1 }).ToImmutableArray());
        services.AddSingleton(drops);
    };

    private static async Task<(TickWorld World, MonsterEntity Mob)> FightAsync(int players, Action<IServiceCollection>? configure = null,
        IReadOnlyDictionary<string, string?>? settings = null)
    {
        var world = new TickWorld(mobs: 1, players: players, configure: configure, settings: settings, firstPlayerId: 1,
            items: new TickAllocationTests.Protos(new ItemData { Id = 101, Size = 1 }, new ItemData { Id = 102, Size = 1 }, new ItemData { Id = 103, Size = 50 })); // 103 fits no bag
        await ((ILoadable)world.Get<IExperienceManager>()).LoadAsync(TestContext.Current.CancellationToken);
        var mob = world.Monsters[0];
        for (var i = 0; i < world.Players.Count; i++)
        {
            var p = world.Players[i];
            p.Player.Level = 10;
            p.Player.Experience = 0;
            p.Health = int.MaxValue;
            p.Move(mob.PositionX + 100 + i * 10, mob.PositionY);
            p.TookPart();
        }

        world.Tick(10);
        mob.Health = 100;
        return (world, mob);
    }

    private static void Hit(MonsterEntity mob, PlayerEntity by, int damage) => mob.Damage(by, EDamageType.NORMAL, damage);

    [Fact]
    public async Task TheOneWithMostDamage_TakesAFifthFirst_ThenTheDamageShareOfTheRest()
    {
        var (world, mob) = await FightAsync(2);
        using var _w = world;
        var (a, b) = (world.Players[0], world.Players[1]);

        Hit(mob, a, 30);
        Hit(mob, b, 70); // the killing blow is the bigger one: b has the 20 %

        mob.Dead.Should().BeTrue();
        a.GetPoint(EPoint.EXPERIENCE).Should().Be(24, "80 x 30 / 100");
        b.GetPoint(EPoint.EXPERIENCE).Should().Be(76, "20 + 80 x 70 / 100");
    }

    [Fact]
    public async Task TheKiller_IsNotTheOneWhoTakesTheFifth_WhenAnotherDidMore()
    {
        var (world, mob) = await FightAsync(2);
        using var _w = world;
        var (a, b) = (world.Players[0], world.Players[1]);

        Hit(mob, a, 70);
        Hit(mob, b, 30); // b kills it

        (a.GetPoint(EPoint.EXPERIENCE), b.GetPoint(EPoint.EXPERIENCE)).Should().Be((76, 24));
    }

    [Fact]
    public async Task ATie_GivesTheFifthToTheFirstToHit()
    {
        var (world, mob) = await FightAsync(2);
        using var _w = world;

        Hit(mob, world.Players[1], 50);
        Hit(mob, world.Players[0], 50);

        (world.Players[0].GetPoint(EPoint.EXPERIENCE), world.Players[1].GetPoint(EPoint.EXPERIENCE)).Should().Be((40, 60));
    }

    [Fact]
    public async Task AloneOnTheMonster_TakesItAll()
    {
        var (world, mob) = await FightAsync(2);
        using var _w = world;

        Hit(mob, world.Players[0], 100);

        (world.Players[0].GetPoint(EPoint.EXPERIENCE), world.Players[1].GetPoint(EPoint.EXPERIENCE)).Should().Be((100, 0));
    }

    /// <summary>A hit 40 by A, and 30 + 30 by B and C in a party: the party did 60, the most, so it takes the fifth and shares it inside</summary>
    [Fact]
    public async Task AParty_CountsAsOneForTheFifth_WithTheDamageOfItsMembersAdded()
    {
        var (world, mob) = await FightAsync(3);
        using var _w = world;
        var (a, b, c) = (world.Players[0], world.Players[1], world.Players[2]);
        var party = new PartyData { LeaderId = b.Player.Id, Members = [new PartyMember(b.Player.Id, b.Name), new PartyMember(c.Player.Id, c.Name)] };
        b.SetParty(party);
        c.SetParty(party);
        b.TookPart();
        c.TookPart();

        Hit(mob, a, 40);
        Hit(mob, b, 30);
        Hit(mob, c, 30);

        a.GetPoint(EPoint.EXPERIENCE).Should().Be(32, "80 x 40 / 100, and no fifth: it is not the one with the most");
        var inside = b.GetPoint(EPoint.EXPERIENCE) + c.GetPoint(EPoint.EXPERIENCE);
        inside.Should().BeGreaterThanOrEqualTo(68, "20 + 80 x 60 / 100, and the party bonus on top");
        b.GetPoint(EPoint.EXPERIENCE).Should().Be(c.GetPoint(EPoint.EXPERIENCE));
    }

    private static string?[] Owners(TickWorld world, MonsterEntity mob, params uint[] ids)
    {
        world.Tick(10); // the ground items come onto the map with the next tick
        return [.. ids.Select(id => ((Map)mob.Map!).Entities.OfType<GroundItem>().Single(g => g.Item.ItemId == id).OwnerName)];
    }

    private static string Name(TickWorld world, int player) => world.Players[player].Name;

    /// <summary>A 55, B 30, C 10, D 5 of 100: three items from the last made to the first go to A, B, C; D has less than a tenth</summary>
    [Fact]
    public async Task TwoOrMoreItems_GoInTurn_ToThoseWithATenthOfTheDamage_HighestFirst_FromTheLastItem()
    {
        var (world, mob) = await FightAsync(4, Drops(101, 102, 103));
        using var _w = world;

        Hit(mob, world.Players[3], 5);
        Hit(mob, world.Players[2], 10);
        Hit(mob, world.Players[1], 30);
        Hit(mob, world.Players[0], 55);

        Owners(world, mob, 103, 102, 101).Should().Equal(Name(world, 0), Name(world, 1), Name(world, 2));
    }

    [Fact]
    public async Task AfterTheLastInTheList_TheTurnsBeginAgain()
    {
        var (world, mob) = await FightAsync(2, Drops(101, 102, 103));
        using var _w = world;

        Hit(mob, world.Players[0], 60);
        Hit(mob, world.Players[1], 40);

        Owners(world, mob, 103, 102, 101).Should().Equal(Name(world, 0), Name(world, 1), Name(world, 0));
    }

    [Fact]
    public async Task OneItem_BelongsToTheBiggestDamager_NotToTheKiller()
    {
        var (world, mob) = await FightAsync(2, Drops(101));
        using var _w = world;

        Hit(mob, world.Players[0], 70);
        Hit(mob, world.Players[1], 30); // b kills it

        Owners(world, mob, 101).Should().Equal(Name(world, 0));
    }

    /// <summary>The party has the most damage (60) and wins the 20 % of the experience, but the item is of the biggest character, A with 40</summary>
    [Fact]
    public async Task OneItem_BelongsToTheBiggestCharacter_NotToTheBiggestParty()
    {
        var (world, mob) = await FightAsync(3, Drops(101));
        using var _w = world;
        var (a, b, c) = (world.Players[0], world.Players[1], world.Players[2]);
        var party = new PartyData { LeaderId = b.Player.Id, Members = [new PartyMember(b.Player.Id, b.Name), new PartyMember(c.Player.Id, c.Name)] };
        b.SetParty(party);
        c.SetParty(party);

        Hit(mob, a, 40);
        Hit(mob, b, 30);
        Hit(mob, c, 30);

        Owners(world, mob, 101).Should().Equal(a.Name);
    }

    [Fact]
    public async Task WhenNobodyHasATenth_TheItemsHaveNoOwner()
    {
        var (world, mob) = await FightAsync(12, Drops(101, 102));
        using var _w = world;
        mob.Health = 96;

        foreach (var p in world.Players) Hit(mob, p, 8); // 8 of 96 each: under a tenth

        Owners(world, mob, 101, 102).Should().Equal(null, null);
    }

    /// <summary>
    /// A is in a party with B (who did nothing); D is alone. A 60, D 40, three items: the last goes to A, whose turn in the party is
    /// A; the next to D; the first to A again, and the party's pointer has moved to B
    /// </summary>
    [Fact]
    public async Task TheTurnOfAPartyMember_GoesRoundHisPartyInItsOwnOrder_KeptFromMonsterToMonster()
    {
        var (world, mob) = await FightAsync(4, Drops(101, 102, 103));
        using var _w = world;
        var (a, b) = (world.Players[0], world.Players[1]);
        var party = new PartyData { LeaderId = a.Player.Id, Members = [new PartyMember(a.Player.Id, a.Name), new PartyMember(b.Player.Id, b.Name)] };
        a.SetParty(party);
        b.SetParty(party);

        Hit(mob, a, 60);
        Hit(mob, world.Players[3], 40);

        Owners(world, mob, 103, 102, 101).Should().Equal(a.Name, world.Players[3].Name, b.Name);
        party.ItemTurn.Should().Be(0, "A, then B, and round again");
    }

    [Fact]
    public async Task APartyMemberFarAway_IsSkipped_AndTheOneInLineKeepsTheItem()
    {
        var (world, mob) = await FightAsync(3, Drops(101, 102));
        using var _w = world;
        var (a, b) = (world.Players[0], world.Players[1]);
        var party = new PartyData { LeaderId = a.Player.Id, Members = [new PartyMember(b.Player.Id, b.Name), new PartyMember(a.Player.Id, a.Name)] };
        a.SetParty(party);
        b.SetParty(party);
        b.Move(mob.PositionX + 3500, mob.PositionY); // 35 m: in the 50 m of the damage, out of the 30 m of the party's turn

        Hit(mob, a, 100);

        Owners(world, mob, 102, 101).Should().Equal(a.Name, a.Name);
    }

    /// <summary>The owner takes it; a player of another party, or none, may not before the ownership ends</summary>
    [Fact]
    public async Task AStrangerInAnotherParty_CannotTakeAnOwnedItem()
    {
        var (world, mob) = await FightAsync(3, Drops(101));
        using var _w = world;
        var (a, c) = (world.Players[0], world.Players[2]);
        var other = new PartyData { LeaderId = c.Player.Id, Members = [new PartyMember(c.Player.Id, c.Name), new PartyMember(99, "Ghost")] };
        c.SetParty(other);

        Hit(mob, a, 100);
        world.Tick(10);
        var item = ((Map)mob.Map!).Entities.OfType<GroundItem>().Single();
        item.OwnerName.Should().Be(a.Name);

        await c.PickupAsync(item);

        item.TryClaim().Should().BeTrue("it was not taken: nobody claimed it");
    }

    [Fact]
    public async Task TheAlignmentOfAKill_IsTheBiggestDamagersAlone_NotTheKillers()
    {
        var (world, mob) = await FightAsync(2);
        using var _w = world;
        var (a, b) = (world.Players[0], world.Players[1]);
        var before = (a.Alignment, b.Alignment);

        Hit(mob, a, 70);
        Hit(mob, b, 30); // b kills it

        mob.Dead.Should().BeTrue();
        a.Alignment.Should().BeGreaterThan(before.Item1);
        b.Alignment.Should().Be(before.Item2);
    }

    /// <summary>The party has the most damage but the biggest damager is one character: A, alone with 40, has the alignment and nobody of the party</summary>
    [Fact]
    public async Task TheAlignment_IsNotSharedWithTheBiggestsParty()
    {
        var (world, mob) = await FightAsync(3);
        using var _w = world;
        var (a, b, c) = (world.Players[0], world.Players[1], world.Players[2]);
        var party = new PartyData { LeaderId = b.Player.Id, Members = [new PartyMember(b.Player.Id, b.Name), new PartyMember(c.Player.Id, c.Name)] };
        b.SetParty(party);
        c.SetParty(party);
        var before = (a.Alignment, b.Alignment, c.Alignment);

        Hit(mob, a, 40);
        Hit(mob, b, 30);
        Hit(mob, c, 30);

        a.Alignment.Should().BeGreaterThan(before.Item1);
        (b.Alignment, c.Alignment).Should().Be((before.Item2, before.Item3));
    }

    /// <summary>A monster called by a metin gives the players half; the other half goes to the stone, which pays it when it breaks</summary>
    [Fact]
    public async Task AMonsterCalledByAStone_GivesHalfToThePlayers_AndHalfToTheStoneThatPaysItWhenItBreaks()
    {
        var (world, mob) = await FightAsync(2);
        using var _w = world;
        var (a, b) = (world.Players[0], world.Players[1]);
        var stone = ((Map)mob.Map!).SpawnMonster(44, 5, 5)!;
        world.Tick(10);
        mob.CalledBy = stone;

        Hit(mob, a, 100);

        a.GetPoint(EPoint.EXPERIENCE).Should().Be(50, "half of the 100");
        stone.GetPoint(EPoint.EXPERIENCE).Should().Be(150, "its own 100 and the other half");
        stone.Health = 10;
        stone.Move(a.PositionX + 100, a.PositionY);
        Hit(stone, b, 10);
        b.GetPoint(EPoint.EXPERIENCE).Should().Be(150, "the stone pays what it holds to who breaks it");
    }

    [Fact]
    public async Task AMonsterThatTheStoneDoesNotHold_GivesAllItsExperience()
    {
        var (world, mob) = await FightAsync(1);
        using var _w = world;

        Hit(mob, world.Players[0], 100); // called by nobody

        world.Players[0].GetPoint(EPoint.EXPERIENCE).Should().Be(100);
    }

    private static readonly Dictionary<string, string?> NothingWithoutExperience = new() { ["Game:Drops:NothingWithoutExperience"] = "true" };

    [Fact]
    public async Task WithTheSettingOn_AMonsterWithNoExperience_GivesNoItemsAndNoAlignment()
    {
        var (world, mob) = await FightAsync(1, Drops(101), NothingWithoutExperience);
        using var _w = world;
        mob.Proto.Experience = 0;
        var before = world.Players[0].Alignment;

        Hit(mob, world.Players[0], 100);

        world.Tick(10);
        ((Map)mob.Map!).Entities.OfType<GroundItem>().Should().BeEmpty();
        world.Players[0].Alignment.Should().Be(before);
    }

    [Fact]
    public async Task WithTheSettingOn_AMonsterWithExperience_DropsAsAlways()
    {
        var (world, mob) = await FightAsync(1, Drops(101), NothingWithoutExperience);
        using var _w = world;

        Hit(mob, world.Players[0], 100);

        Owners(world, mob, 101).Should().Equal(world.Players[0].Name);
        world.Players[0].Alignment.Should().BeGreaterThan(0);
    }

    [Fact]
    public async Task WithTheSettingOff_AMonsterWithNoExperience_StillDrops()
    {
        var (world, mob) = await FightAsync(1, Drops(101));
        using var _w = world;
        mob.Proto.Experience = 0;

        Hit(mob, world.Players[0], 100);

        Owners(world, mob, 101).Should().Equal(world.Players[0].Name);
    }

    private static PartyData PartyOf(params PlayerEntity[] members) =>
        new() { LeaderId = members[0].Player.Id, Members = members.Select(m => new PartyMember(m.Player.Id, m.Name)).ToList() };

    private static async Task<GroundItem> OwnedItemAsync(TickWorld world, MonsterEntity mob, PlayerEntity owner)
    {
        Hit(mob, owner, 100);
        world.Tick(10);
        var item = ((Map)mob.Map!).Entities.OfType<GroundItem>().Single();
        item.OwnerName.Should().Be(owner.Name);
        await Task.CompletedTask;
        return item;
    }

    [Fact]
    public async Task TheOwner_TakesHisItemUp()
    {
        var (world, mob) = await FightAsync(1, Drops(101));
        using var _w = world;
        var item = await OwnedItemAsync(world, mob, world.Players[0]);

        await world.Players[0].PickupAsync(item);

        world.Players[0].Inventory.Items.Should().ContainSingle(i => i.ItemId == 101);
    }

    /// <summary>A member of the owner's party takes it up in the owner's time: it goes to the owner, who is near and has room</summary>
    [Fact]
    public async Task AMemberOfTheOwnersParty_TakingTheItemUp_HandsItToTheOwner()
    {
        var (world, mob) = await FightAsync(2, Drops(101));
        using var _w = world;
        var (a, b) = (world.Players[0], world.Players[1]);
        var party = PartyOf(a, b);
        a.SetParty(party);
        b.SetParty(party);
        var item = await OwnedItemAsync(world, mob, a);

        await b.PickupAsync(item);

        a.Inventory.Items.Should().ContainSingle(i => i.ItemId == 101);
        b.Inventory.Items.Should().BeEmpty();
    }

    [Fact]
    public async Task AMemberOfTheOwnersParty_IsRefused_WhenTheOwnerIsFarFromTheItem()
    {
        var (world, mob) = await FightAsync(2, Drops(101));
        using var _w = world;
        var (a, b) = (world.Players[0], world.Players[1]);
        var party = PartyOf(a, b);
        a.SetParty(party);
        b.SetParty(party);
        var item = await OwnedItemAsync(world, mob, a);
        a.Move(item.PositionX + 6000, item.PositionY); // past the 50 m

        await b.PickupAsync(item);

        a.Inventory.Items.Should().BeEmpty();
        b.Inventory.Items.Should().BeEmpty();
        item.TryClaim().Should().BeTrue("nobody took it");
    }

    [Fact]
    public async Task AStrangerWithNoParty_CannotTakeAnOwnedItem()
    {
        var (world, mob) = await FightAsync(3, Drops(101));
        using var _w = world;
        var (a, c) = (world.Players[0], world.Players[2]);
        a.SetParty(PartyOf(a, world.Players[1]));
        var item = await OwnedItemAsync(world, mob, a);

        await c.PickupAsync(item);

        c.Inventory.Items.Should().BeEmpty();
        a.Inventory.Items.Should().BeEmpty();
        item.TryClaim().Should().BeTrue("nobody took it");
    }

    [Fact]
    public async Task AMemberOfTheOwnersParty_IsRefused_WhenTheOwnerHasLeft()
    {
        var (world, mob) = await FightAsync(2, Drops(101));
        using var _w = world;
        var (a, b) = (world.Players[0], world.Players[1]);
        var party = PartyOf(a, b);
        a.SetParty(party);
        b.SetParty(party);
        var item = await OwnedItemAsync(world, mob, a);
        a.LeftTheGame = true;

        await b.PickupAsync(item);

        a.Inventory.Items.Should().BeEmpty();
        item.TryClaim().Should().BeTrue("nobody took it");
    }

    /// <summary>The owner has no room: the item stays on the ground in his name, for him and for a member who tries, until the ownership ends</summary>
    [Fact]
    public async Task AnOwnersFullBag_LeavesTheItemOnTheGroundInHisName()
    {
        var (world, mob) = await FightAsync(2, Drops(103));
        using var _w = world;
        var (a, b) = (world.Players[0], world.Players[1]);
        var party = PartyOf(a, b);
        a.SetParty(party);
        b.SetParty(party);
        var item = await OwnedItemAsync(world, mob, a);

        await a.PickupAsync(item);
        await b.PickupAsync(item);

        item.OwnerName.Should().Be(a.Name);
        a.Inventory.Items.Should().BeEmpty();
        b.Inventory.Items.Should().BeEmpty();
        item.TryClaim().Should().BeTrue("still there, for the owner when he has room");
    }

    /// <summary>The leader left: a party of one. The pointer of the turn may be anywhere (members change under it): it only picks among who is there</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(7)]
    [InlineData(-3)]
    public async Task AParty_OfOneLeaderWhoLeft_GivesTheTurnToTheOneThatIsThere_WhateverThePointer(int pointer)
    {
        var (world, mob) = await FightAsync(1, Drops(102, 101));
        using var _w = world;
        var a = world.Players[0];
        var party = PartyOf(a);
        party.ItemTurn = pointer;
        a.SetParty(party);

        Hit(mob, a, 100);

        Owners(world, mob, 102, 101).Should().Equal(a.Name, a.Name);
    }

    [Fact]
    public async Task AMemberWhoLeftThePartyBetweenTwoKills_IsSkipped_WithoutLosingAnItem()
    {
        var (world, mob) = await FightAsync(3, Drops(102, 101));
        using var _w = world;
        var (a, b, c) = (world.Players[0], world.Players[1], world.Players[2]);
        var party = PartyOf(a, b, c);
        party.ItemTurn = 2; // c is next
        foreach (var p in new[] { a, b, c }) p.SetParty(party);
        party.Members = [party.Members[0], party.Members[1]]; // c left: the list is shorter than the pointer

        Hit(mob, a, 100);

        Owners(world, mob, 102, 101).Should().OnlyContain(n => n == a.Name || n == b.Name);
    }

    /// <summary>The extra experience belongs to the stone that was called by; the next stone of the place starts from its own</summary>
    [Fact]
    public async Task TheStonesExtraExperience_DoesNotPassToTheNextStone()
    {
        var (world, mob) = await FightAsync(1);
        using var _w = world;
        var map = (Map)mob.Map!;
        var first = map.SpawnMonster(44, 5, 5)!;
        world.Tick(10);
        mob.CalledBy = first;
        Hit(mob, world.Players[0], 100);
        first.GetPoint(EPoint.EXPERIENCE).Should().Be(150);
        first.Die();
        world.Tick(10);

        var next = map.SpawnMonster(44, 5, 5)!;

        next.GetPoint(EPoint.EXPERIENCE).Should().Be(100, "the proto's, nothing of the first");
    }

    [Fact]
    public async Task AMonsterWithMoreExperienceThanAnIntCanHold_StillGivesTheCappedShare()
    {
        var (world, mob) = await FightAsync(1);
        using var _w = world;
        mob.Proto.Experience = uint.MaxValue;

        Hit(mob, world.Players[0], 100);

        world.Players[0].GetPoint(EPoint.EXPERIENCE).Should().BeGreaterThan(0, "not a negative number, which gives nothing");
    }
}
