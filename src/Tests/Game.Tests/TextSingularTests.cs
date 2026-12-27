using AwesomeAssertions;
using Pallasite.API;
using Pallasite.Game;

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

    [Theory]
    [InlineData(1, "Falta 1 dia, resta 1 ponto e falta cerca de 1 hora.", "1 day is left, 1 point and about 1 hour is left.")]
    [InlineData(21, "Faltam 21 dias, restam 21 pontos e faltam cerca de 21 horas.", "21 days are left, 21 points and about 21 hours are left.")]
    public void TheVerbAndTheWordInBrackets_FollowTheCount(int n, string pt, string en)
    {
        var text = new Text("test.left", "Faltam {0} dia(s), restam {0} pontos e faltam cerca de {0} horas.", "{0} day(s) are left, {0} points and about {0} hours are left.");
        text.Format(Language.Pt, n).Should().Be(pt);
        text.Format(Language.En, n).Should().Be(en);
    }

    [Fact]
    public void TheHorsesTests_AreSaidForOneAndForMany()
    {
        Texts.Horse.TrainRideStarted.Format(Language.Pt, 1).Should().Contain("cavalga até 1 sítio sem");
        Texts.Horse.TrainRideStarted.Format(Language.En, 1).Should().Contain("ride to 1 place without");
        Texts.Horse.TrainRideStarted.Format(Language.Pt, 3).Should().Contain("até 3 sítios sem");
        Texts.Horse.TrainBigStarted.Format(Language.Pt, 1, 1).Should().Contain("1 abate em 1 minuto.");
        Texts.Horse.TrainWait.Format(Language.Pt, 1).Should().Contain("falta cerca de 1 hora.");
        Texts.Horse.TrainWait.Format(Language.En, 24).Should().Contain("24 hours are left");
    }

    [Fact]
    public void EachArgumentIsLookedAt_AndTheLinesToo()
    {
        Far.Format(Language.Pt, 1, 5).Should().Be("Afasta-te 1 metro e 5 minutos.");
        Far.Format(Language.En, 3, 1).Should().Be("Move 3 metres and 1 minute away.");
        Far.Line(1, 1).For(Language.En).Should().Be("Move 1 metre and 1 minute away.");
    }
}
