using System.Text;
using AwesomeAssertions;
using Pallasite.API;
using Pallasite.Game;
using Xunit;

namespace Game.Tests;

/// <summary>The place names on the portals of the big map: both languages, and each fits its 24 bytes whole</summary>
public class PlaceNamesTests
{
    [Fact]
    public void EveryPlace_HasBothLanguages_AndFitsTheMark()
    {
        var western = CodePagesEncodingProvider.Instance.GetEncoding(1252, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback)!;
        foreach (var place in Texts.Places.Names.Values.Append(Texts.Places.Unknown))
        {
            place.Problem.Should().BeNull(place.Id);
            foreach (var language in Enum.GetValues<Language>())
            {
                western.GetByteCount(place.Format(language)).Should().BeInRange(1, 24, "{0} in {1}", place.Id, language);
            }
        }
    }

    [Theory]
    [InlineData("metin2_map_a1", "Yongan", "Yongan")]
    [InlineData("metin2_map_b1", "Joan", "Joan")]
    [InlineData("metin2_map_c1", "Pyungmoo", "Pyungmoo")]
    [InlineData("metin2_map_a3", "Yayang", "Yayang")]
    [InlineData("metin2_map_b3", "Bokjung", "Bokjung")]
    [InlineData("metin2_map_c3", "Bakra", "Bakra")]
    [InlineData("metin2_map_spiderdungeon_03", "Caverna das Aranhas", "Spider Dungeon")]
    [InlineData("metin2_map_monkey_dungeon2", "Caverna dos Macacos", "Monkey Dungeon")]
    [InlineData("metin2_map_skipia_dungeon_02", "Gruta das Almas", "Grotto of Exile")]
    [InlineData("map_n_threeway", "Vale Seungryong", "Seungryong Valley")]
    [InlineData("metin2_map_n_flame_01", "Terra do Fogo", "Doyyumhwan")]
    [InlineData("metin2_map_trent", "Floresta Fantasma", "Lungsam")]
    [InlineData("metin2_map_deviltower1", "Torre Demoníaca", "Demon Tower")]
    [InlineData("metin2_map_monkey_dungeon_12", "Caverna dos Macacos", "Monkey Dungeon")]
    [InlineData("metin2_map_monkey_dungeon_13", "Caverna dos Macacos", "Monkey Dungeon")]
    [InlineData("metin2_map_WL_01", "Planície Seca", "Snakefield")]
    [InlineData("metin2_map_nusluck01", "Terra dos Gigantes", "Land of Giants")]
    [InlineData("Metin2_map_CapeDragonHead", "Cabo Fogo de Dragão", "Cape Dragon Fire")]
    [InlineData("metin2_map_BayBlackSand", "Baía de Nephrite", "Nephrite Bay")]
    [InlineData("metin2_map_Mt_Thunder", "Montanhas do Trovão", "Thunder Mountains")]
    [InlineData("metin2_map_dawnmistwood", "Falésia de Gautama", "Gautama Cliff")]
    [InlineData("metin2_map_guild_01", "Jungrang", "Jungrang")]
    [InlineData("metin2_map_guild_02", "Waryong", "Waryong")]
    [InlineData("metin2_map_guild_03", "Imha", "Imha")]
    public void APlace_HasItsOneName(string map, string pt, string en) =>
        (Texts.Places.Of(map).Format(Language.Pt), Texts.Places.Of(map).Format(Language.En)).Should().Be((pt, en));

    [Fact]
    public void AMapWithNoNameHere_IsAPortal_NeverItsDataName() =>
        Texts.Places.Of("metin2_map_something").Format(Language.Pt).Should().Be("Portal");
}
