using AwesomeAssertions;
using Pallasite.API;
using Pallasite.Game;

namespace Game.Tests;

/// <summary>Whole numbers of 1000 or more have the separator of the player's language in every text, from the one place of the formatting</summary>
public class TextFormatTests
{
    private static readonly Text Prize = new("test.prize", "Recebeste {0} yang.", "You got {0} yang.");
    private static readonly Text Two = new("test.two", "{0} de {1}", "{0} of {1}");
    private static readonly Text Fixed = new("test.fixed", "{0:F1} e {1}", "{0:F1} and {1}");

    [Fact]
    public void ABigNumber_HasTheSeparatorOfTheLanguage()
    {
        Prize.Format(Language.Pt, 600_000).Should().Be("Recebeste 600.000 yang.");
        Prize.Format(Language.En, 600_000).Should().Be("You got 600,000 yang.");
        Prize.Format(Language.Pt, 1_234_567_890L).Should().Be("Recebeste 1.234.567.890 yang.");
        Prize.Format(Language.Pt, 4_000_000_000u).Should().Be("Recebeste 4.000.000.000 yang.");
        Prize.Line(600_000).For(Language.En).Should().Be("You got 600,000 yang.");
        Prize.Format(Language.Pt, new object?[] { 1000 }).Should().Be("Recebeste 1.000 yang.");
    }

    [Fact]
    public void ASmallNumber_AFormattedOne_AndWhatIsNotAWholeNumber_AreWrittenAsBefore()
    {
        Prize.Format(Language.Pt, 999).Should().Be("Recebeste 999 yang.");
        Prize.Format(Language.Pt, -999).Should().Be("Recebeste -999 yang.");
        Prize.Format(Language.Pt, -12_000).Should().Be("Recebeste -12.000 yang.");
        Fixed.Format(Language.Pt, 1234.56, 30_000).Should().Be("1234.6 e 30.000");
        Prize.Format(Language.En, 1234.5).Should().Be("You got 1234.5 yang.");
        Prize.Format(Language.En, "a name").Should().Be("You got a name yang.");
        Two.Format(Language.Pt, 5_000, "x").Should().Be("5.000 de x");
    }

    [Fact]
    public void AnIdIsWrittenWithNoSeparator_AndThePriceBesideItKeepsIt()
    {
        foreach (var language in new[] { Language.Pt, Language.En })
        {
            var listing = Texts.Market.WarnListing.Format(language, new object?[] { 12529u, 600_000L, 700_000L, 1_234_567L, "acct" });
            listing.Should().Contain("12529").And.Contain("1234567").And.NotContain("12.529").And.NotContain("12,529");
            listing.Should().Match(language == Language.En ? "*600,000*700,000*" : "*600.000*700.000*");

            var price = Texts.Market.WarnPrice.Format(language, new object?[] { 12529u, 600_000L, 700_000L, 1_234_567L, "a", "b" });
            price.Should().Contain("12529").And.Contain("1234567");

            Texts.Gm.GuildId.Format(language, 12_345u).Should().Contain("12345");
            Texts.Gm.GuildOwnerId.Format(language, 12_345u).Should().Contain("12345");
            Texts.Gm.SkillBookNotFound.Format(language, 50_300u).Should().Contain("50300");
            Texts.Gm.FlagValue.Format(language, "flag", 4_000L).Should().Be("flag = 4000");
        }
    }
}
