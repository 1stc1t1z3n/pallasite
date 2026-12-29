using AwesomeAssertions;
using Pallasite.Game;
using Pallasite.Tests;

namespace Game.Tests;

/// <summary>The Fugitive's Cape at a kill (docs/design/special-slots.md)</summary>
public class FugitiveCapeTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public void KillingAHiddenNegativeRank_CostsAsKillingAnInnocent(bool worn, bool costs)
    {
        using var world = new TickWorld(0, 2, firstPlayerId: 10);
        var (victim, killer) = (world.Players[0], world.Players[1]);
        victim.AddAlignment(-5000);
        if (worn) victim.OverrideSpecialGains(new SpecialGains { HideRank = true });

        for (var i = 0; i < 50; i++) victim.PunishMurder(killer, duel: false); // some are spared by the roll

        (killer.Alignment < 0).Should().Be(costs);
        victim.Alignment.Should().Be(-5000, "the real rank stays");
    }
}
