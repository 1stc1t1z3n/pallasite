using AwesomeAssertions;
using NSubstitute;
using Pallasite.API;
using Pallasite.API.Game.World;
using Pallasite.Game;
using Xunit;

namespace Game.Tests;

/// <summary>The buttons of an NPC with several things to offer are in the language of the player, and never empty</summary>
public class NpcButtonTests
{
    private static IPlayerEntity Player(Language language)
    {
        var player = Substitute.For<IPlayerEntity>();
        player.Connection.Locale.Returns(language == Language.Pt ? "pt" : "en");
        return player;
    }

    [Theory]
    [InlineData(Language.Pt, "Loja", "Armazém")]
    [InlineData(Language.En, "Shop", "Storage")]
    public void TheShopAndTheStorekeeper_HaveAButtonInTheLanguageOfThePlayer(Language language, string shop, string storage)
    {
        var player = Player(language);

        new GameEventManager.NpcClickEvent { Name = "", Label = Texts.Shops.ButtonName }.LabelFor(player).Should().Be(shop);
        new GameEventManager.NpcClickEvent { Name = "x", Label = Texts.Storage.ButtonName }.LabelFor(player).Should().Be(storage);
    }

    [Fact]
    public void AnEventWithoutALabel_KeepsItsName()
    {
        new GameEventManager.NpcClickEvent { Name = "Guild" }.LabelFor(Player(Language.Pt)).Should().Be("Guild");
    }
}
