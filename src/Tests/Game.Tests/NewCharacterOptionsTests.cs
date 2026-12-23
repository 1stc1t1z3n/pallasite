using AwesomeAssertions;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Game.Types.Players;
using Pallasite.Game.Extensions;
using Xunit;

namespace Game.Tests;

public class NewCharacterOptionsTests
{
    [Fact]
    public void ByDefault_ANewCharacterGetsNothing_AndAConfiguredClassGetsItsList()
    {
        var options = new NewCharacterOptions { Items = { ["Warrior"] = [new StartItem(27001, 5)], ["Sura"] = [] } };

        new NewCharacterOptions().Enabled.Should().BeFalse();
        new NewCharacterOptions().ItemsOf(EPlayerClassGendered.WARRIOR_MALE).Should().BeEmpty();
        options.ItemsOf(EPlayerClassGendered.WARRIOR_FEMALE).Should().ContainSingle(i => i.Vnum == 27001 && i.Count == 5 && i.Slot == null);
        options.ItemsOf(EPlayerClassGendered.SURA_MALE).Should().BeEmpty();
        options.ItemsOf(EPlayerClassGendered.SHAMAN_FEMALE).Should().BeEmpty("a class that is not listed gets nothing");
        options.IsValid.Should().BeTrue();
    }

    [Fact]
    public void ABadValue_IsRefused()
    {
        new NewCharacterOptions { Gold = NewCharacterOptions.MaxGold + 1 }.IsValid.Should().BeFalse();
        new NewCharacterOptions { Items = { ["Mage"] = [] } }.IsValid.Should().BeFalse("no such class");
        new NewCharacterOptions { Items = { ["Sura"] = [new StartItem(10, 1, EquipmentSlot.WEAPON), new StartItem(11, 1, EquipmentSlot.WEAPON)] } }.IsValid.Should().BeFalse("two items in one slot");
        new NewCharacterOptions { Items = { ["Sura"] = [new StartItem(10, 0)] } }.IsValid.Should().BeFalse("a count of 0");
        new NewCharacterOptions { Items = { ["Sura"] = [new StartItem(10, 2, EquipmentSlot.WEAPON)] } }.IsValid.Should().BeFalse("a worn stack");
    }
}
