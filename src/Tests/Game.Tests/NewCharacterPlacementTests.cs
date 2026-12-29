using AwesomeAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Game.Types.Players;
using Pallasite.Game;
using Pallasite.Game.Extensions;
using Pallasite.Game.Persistence;
using Xunit;
using Game.Caching;

namespace Game.Tests;

/// <summary>What a new character is given, as <see cref="PlayerManager"/> writes it: a worn item that does not fit its place goes to the bag, a count on an item that does not stack is 1</summary>
public class NewCharacterPlacementTests
{
    private const uint FAMILY = 180, SWORD = 10, ARMOUR = 11200, POTION = 27001, RING = 28000, BELL = 5000;
    private const uint WORN = 5 * 9 * 4;

    private static ItemData Proto(uint id, EWearFlags wear, bool stack = false, uint level = 0) => new()
    {
        Id = id, Size = id == ARMOUR ? (byte)3 : (byte)1, WearFlags = (uint)wear, Flags = stack ? 1u << 2 : 0, Values = [0, 0, 0, 0, 0, 0],
        Limits = level > 0 ? [new ItemLimitData { Type = (byte)ELimitType.LEVEL, Value = level }] : [],
    };

    private static async Task<(PlayerData Player, List<StartingItem> Items)> CreateAsync(params StartItem[] kit)
    {
        var protos = new[] { Proto(SWORD, EWearFlags.WEAPON), Proto(ARMOUR, EWearFlags.BODY), Proto(POTION, 0, stack: true), Proto(RING, EWearFlags.EARRINGS), Proto(BELL, EWearFlags.WEAPON, level: 10), Proto(FAMILY, EWearFlags.WEAPON) }
            .ToDictionary(p => p.Id);
        var items = Substitute.For<IItemManager>();
        items.GetItem(Arg.Any<uint>()).Returns(c => protos.GetValueOrDefault(c.Arg<uint>()));
        items.CreateItem(Arg.Any<ItemData>(), Arg.Any<byte>()).Returns(c =>
        {
            var made = new ItemInstance { ItemId = c.Arg<ItemData>().Id, Count = 1 };
            made.Attributes[0] = new ItemAttribute(72, -7); // what the item manager makes a weapon of these with
            return made;
        });
        var jobs = Substitute.For<IJobManager>();
        jobs.Get(Arg.Any<EPlayerClassGendered>()).Returns(new Job { St = 1, Ht = 1, Dx = 1, Iq = 1 });
        var db = Substitute.For<IDbPlayerRepository>();
        db.GetPlayersAsync(Arg.Any<Guid>()).Returns([]);
        List<StartingItem> written = [];
        PlayerData? player = null;
        await db.CreateAsync(Arg.Do<PlayerData>(p => player = p), Arg.Do<IReadOnlyList<StartingItem>>(i => written = [.. i]));
        var cache = Substitute.For<ICachePlayerRepository>();
        cache.GetTempEmpireAsync(Arg.Any<Guid>()).Returns(EEmpire.SHINSOO);
        var options = new GameOptions { Empire = { [EEmpire.SHINSOO] = new Coordinates(1, 1) } };
        options.NewCharacter.Enabled = true;
        options.NewCharacter.Items["Warrior"] = [.. kit];

        var manager = new PlayerManager(db, cache, NullLogger<PlayerManager>.Instance, jobs, Options.Create(options), items);
        var made = (await manager.CreateAsync(Guid.NewGuid(), 0, "Novato", EPlayerClassGendered.WARRIOR_MALE, 0))!;
        await db.Received(1).CreateAsync(made, Arg.Any<IReadOnlyList<StartingItem>>());
        return (made, written);
    }

    [Fact]
    public async Task AWeaponWithADamagePair_HasItInTheKitToo()
    {
        var (_, items) = await CreateAsync(new StartItem(FAMILY, 1, EquipmentSlot.WEAPON), new StartItem(POTION, 1));

        items.Single(i => i.ItemId == FAMILY).Attributes![0].Should().Be(new ItemAttribute(72, -7));
        items.Single(i => i.ItemId == POTION).Attributes.Should().BeNull();
    }

    [Fact]
    public async Task AWornItemThatFits_IsWornAtItsSlot_AndTheListShowsTheArmour()
    {
        var (player, items) = await CreateAsync(new StartItem(SWORD, 1, EquipmentSlot.WEAPON), new StartItem(ARMOUR, 1, EquipmentSlot.BODY));

        items.Should().BeEquivalentTo([new StartingItem(SWORD, 1, 1, WORN + 4), new StartingItem(ARMOUR, 1, 1, WORN + 0)]);
        player.BodyPart.Should().Be(ARMOUR, "the character list shows the worn armour from the start");
    }

    [Fact]
    public async Task AWornItemThatDoesNotFitItsPlace_GoesIntoTheBag()
    {
        // the armour is no weapon: the game would not let it be worn there
        var (player, items) = await CreateAsync(new StartItem(ARMOUR, 1, EquipmentSlot.WEAPON));

        items.Should().ContainSingle().Which.Should().Be(new StartingItem(ARMOUR, 1, 1, 0));
        player.BodyPart.Should().Be(0);
    }

    [Fact]
    public async Task AWornItemThatTheLevelOfTheCharacterCannotWear_GoesIntoTheBag()
    {
        var (_, items) = await CreateAsync(new StartItem(BELL, 1, EquipmentSlot.WEAPON));

        items.Should().ContainSingle().Which.Should().Be(new StartingItem(BELL, 1, 1, 0), "the bell asks for level 10");
    }

    [Fact]
    public async Task ACountOnAnItemThatDoesNotStack_IsOne_AndOnAStackItIsKept()
    {
        var (_, items) = await CreateAsync(new StartItem(RING, 5), new StartItem(POTION, 5));

        items.Should().BeEquivalentTo([new StartingItem(RING, 1, 1, 0), new StartingItem(POTION, 5, 1, 1)]);
    }
}
