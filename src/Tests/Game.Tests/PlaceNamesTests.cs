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

    [Fact]
    public void AMapWithNoNameHere_IsAPortal_NeverItsDataName() =>
        Texts.Places.Of("metin2_map_something").Format(Language.Pt).Should().Be("Portal");
}
