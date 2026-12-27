using AwesomeAssertions;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Packets;
using Pallasite.Game;
using Pallasite.Game.Dungeons;
using Pallasite.Game.Persistence;
using Pallasite.Game.PlayerUtils;

namespace Game.Tests;

/// <summary>
/// The smith of a rest floor (dungeon-pieces.md, P10 and test 26): the ordinary refine on his terms, one try for each character of the run
/// </summary>
public partial class ItemDropPersistenceTests
{
    private readonly Dictionary<uint, int> _tries = new();

    private DungeonSmith Smith(string takes = "weapon", int plus = 10, bool materials = true, bool yang = true) =>
        new(new PhaseSmiths([new PhaseSmith(102, takes)], ChancePlus: plus, Materials: materials, Yang: yang), takes, _smith, _tries);

    private int Tries => _tries.GetValueOrDefault(_player.Player.Id);

    private async Task<ItemInstance> SwordAndMaterialsAsync()
    {
        var sword = await GiveCountAsync(REFINE_0, 1);
        await GiveCountAsync(MAT_A, 3);
        await GiveCountAsync(MAT_B, 1);
        return sword;
    }

    [Theory]
    [InlineData(60, 10, 70)]
    [InlineData(95, 10, 100)] // never above 100
    [InlineData(60, 0, 60)]
    public async Task Smith_Offer_SaysTheChanceAndTheLoss_AndSpendsNothing(int table, int plus, int shown)
    {
        RefineSetup(probability: table);
        var sword = await SwordAndMaterialsAsync();

        _player.Refinement.OpenAtSmith(_player, Smith(plus: plus), sword);

        var offer = RefineOffers().Should().ContainSingle().Subject;
        (offer.Probability, offer.Cost, offer.MaterialCount, offer.Type).Should().Be((shown, (int)REFINE_COST, 2, 0));
        Said().Should().ContainSingle(x => x.Contains($"{shown} %", StringComparison.Ordinal));
        Tries.Should().Be(0);
    }

    [Fact]
    public async Task Smith_WithoutMaterialsAndYang_AsksNeither()
    {
        RefineSetup(probability: 60, gold: 0);
        var sword = await GiveCountAsync(REFINE_0, 1);
        _player.RollInclusive = (min, _) => min;

        _player.Refinement.OpenAtSmith(_player, Smith(materials: false, yang: false), sword);
        var offer = RefineOffers().Should().ContainSingle().Subject;
        await ConfirmAsync(sword);

        (offer.Cost, offer.MaterialCount, sword.ItemId, Tries).Should().Be((0, 0, REFINE_0 + 1, 1));
    }

    [Theory]
    [InlineData(70, true)] // the chance itself still works
    [InlineData(71, false)]
    public async Task Smith_TheDraw_IsAgainstHisChance_AndTheTryIsSpentEitherWay(int roll, bool success)
    {
        RefineSetup(probability: 60);
        var sword = await SwordAndMaterialsAsync();
        _player.RollInclusive = (_, _) => roll;
        var smith = Smith();
        _player.Refinement.OpenAtSmith(_player, smith, sword);

        await ConfirmAsync(sword);
        await ConfirmAsync(sword); // confirming twice does nothing

        (_player.Inventory.GetItem((ushort)sword.Position) is not null, Tries).Should().Be((success, 1));
        _player.GetPoint(EPoint.GOLD).Should().Be(90_000u);
        (await RowExistsAsync(sword)).Should().Be(success);
        if (success) sword.ItemId.Should().Be(REFINE_0 + 1);
    }

    [Fact]
    public async Task Smith_OneTryForEachCharacter_AlsoAtTheNextSmithOfTheRun()
    {
        RefineSetup();
        var first = await SwordAndMaterialsAsync();
        var second = await SwordAndMaterialsAsync();
        _player.RollInclusive = (min, _) => min;
        _player.Refinement.OpenAtSmith(_player, Smith(), first);
        await ConfirmAsync(first);

        _player.Refinement.OpenAtSmith(_player, Smith(), second); // another rest, or after coming back: the tries are the run's

        RefineOffers().Should().ContainSingle("the one already answered");
        Said().Should().ContainSingle(x => x.Is(Texts.Dungeons.SmithNoTry));
        (second.ItemId, Tries).Should().Be((REFINE_0, 1));
        Smith().Refuses(_player.Player.Id + 1, _itemManager.GetItem(REFINE_0)!).Should().BeNull("another member has his own");
    }

    [Theory]
    [InlineData(false)] // a failure: the delete is refused
    [InlineData(true)] // a success: the update is refused
    public async Task Smith_ASaveThatIsRefused_GivesTheTryBack(bool success)
    {
        RefineSetup();
        var sword = await SwordAndMaterialsAsync();
        _player.RollInclusive = (min, max) => success ? min : max;
        _player.Refinement.OpenAtSmith(_player, Smith(), sword);
        await FailOnAsync(success ? FAIL_UPDATE : FAIL_DELETE);

        await FluentActions.Awaiting(() => ConfirmAsync(sword)).Should().ThrowAsync<DeadLetterException>();

        (sword.ItemId, Tries, _player.GetPoint(EPoint.GOLD)).Should().Be((REFINE_0, 0, 100_000u));
        await StopFailingAsync();
    }

    [Theory]
    [InlineData("kind")]
    [InlineData("top")]
    [InlineData("worn")]
    [InlineData("held")]
    public async Task Smith_APieceHeDoesNotTake_CostsNoTry(string why)
    {
        RefineSetup();
        var sword = await GiveCountAsync(why == "top" ? REFINE_3 : REFINE_0, 1);
        if (why == "worn") sword = new ItemInstance { ItemId = REFINE_0, Count = 1, Window = WindowType.EQUIPMENT, Position = 4 };
        if (why == "held") _player.Bag.Mark(sword);

        _player.Refinement.OpenAtSmith(_player, Smith(why == "kind" ? "armor" : "weapon"), sword);

        RefineOffers().Should().BeEmpty();
        var text = why switch
        {
            "kind" => Texts.Dungeons.SmithNotHisKind, "top" => Texts.Upgrade.MaxLevel, "worn" => Texts.Upgrade.ItemMoved, _ => Texts.Upgrade.ItemUnavailable
        };
        Said().Should().ContainSingle(x => x.Is(text));
        Tries.Should().Be(0);
    }

    [Theory]
    [InlineData("yang")]
    [InlineData("materials")]
    [InlineData("gone")]
    public async Task Smith_ARefusedConfirmation_CostsNoTry(string why)
    {
        RefineSetup(gold: why == "yang" ? 1u : 100_000u);
        var sword = await GiveCountAsync(REFINE_0, 1);
        if (why != "materials")
        {
            await GiveCountAsync(MAT_A, 3);
            await GiveCountAsync(MAT_B, 1);
        }

        var smith = Smith();
        _player.Refinement.OpenAtSmith(_player, smith, sword);
        smith.Gone = why == "gone"; // the rest ended with the window open

        await ConfirmAsync(sword);

        (sword.ItemId, Tries).Should().Be((REFINE_0, 0));
        if (why == "gone") Said().Should().ContainSingle(x => x.Is(Texts.Dungeons.SmithGone));
    }

    [Theory]
    [InlineData(EItemType.WEAPON, EWearFlags.WEAPON, "weapon")]
    [InlineData(EItemType.ARMOR, EWearFlags.BODY, "armor")]
    [InlineData(EItemType.ARMOR, EWearFlags.HEAD, "armor")]
    [InlineData(EItemType.ARMOR, EWearFlags.SHIELD, "armor")]
    [InlineData(EItemType.ARMOR, EWearFlags.SHOES, "jewel")]
    [InlineData(EItemType.ARMOR, EWearFlags.BRACELET, "jewel")]
    [InlineData(EItemType.ARMOR, EWearFlags.NECKLACE, "jewel")]
    [InlineData(EItemType.ARMOR, EWearFlags.EARRINGS, "jewel")]
    public void Smith_EachPiece_IsOfOneKind(EItemType type, EWearFlags wear, string kind)
    {
        var proto = new ItemData { Id = 1, Type = (byte)type, WearFlags = (uint)wear };

        foreach (var takes in new[] { "weapon", "armor", "jewel" })
        {
            (Smith(takes).Refuses(1, proto) is null).Should().Be(takes == kind, takes);
        }
    }
}
