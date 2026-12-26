using AwesomeAssertions;
using Pallasite.API;

namespace Game.Tests;

/// <summary>A time or a distance of exactly 1 is written in the singular, in both languages</summary>
public class TextSingularTests
{
    private static readonly Text Wait = new("test.wait", "Espera {0} segundos.", "Wait {0} seconds.");
    private static readonly Text Far = new("test.far", "Afasta-te {0} metros e {1} minutos.", "Move {0} metres and {1} minutes away.");

    [Theory]
    [InlineData(1, "Espera 1 segundo.", "Wait 1 second.")]
    [InlineData(2, "Espera 2 segundos.", "Wait 2 seconds.")]
    [InlineData(11, "Espera 11 segundos.", "Wait 11 seconds.")]
    [InlineData(21, "Espera 21 segundos.", "Wait 21 seconds.")]
    [InlineData(1000, "Espera 1.000 segundos.", "Wait 1,000 seconds.")]
    public void OnlyALoneOne_IsSingular(int n, string pt, string en)
    {
        Wait.Format(Language.Pt, n).Should().Be(pt);
        Wait.Format(Language.En, n).Should().Be(en);
    }

    [Fact]
    public void EachArgumentIsLookedAt_AndTheLinesToo()
    {
        Far.Format(Language.Pt, 1, 5).Should().Be("Afasta-te 1 metro e 5 minutos.");
        Far.Format(Language.En, 3, 1).Should().Be("Move 3 metres and 1 minute away.");
        Far.Line(1, 1).For(Language.En).Should().Be("Move 1 metre and 1 minute away.");
    }
}
