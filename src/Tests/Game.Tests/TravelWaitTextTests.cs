using AwesomeAssertions;
using Pallasite.API;
using Pallasite.Game;
using Xunit;

namespace Game.Tests;

public class TravelWaitTextTests
{
    /// <summary>The wait also meets who has only logged in: the line may not speak of travelling "again"</summary>
    [Fact]
    public void TheWaitAfterArriving_SaysThatHeHasJustArrived()
    {
        Texts.Travel.TooSoon.Format(Language.Pt, 3).Should().Be("Acabaste de chegar. Espera 3 segundos antes de viajar.");
        Texts.Travel.TooSoon.Format(Language.En, 3).Should().Be("You have just arrived. Wait 3 seconds before you travel.");
    }
}
