using AwesomeAssertions;
using Pallasite.API.Game.Types.Entities;
using Pallasite.Game;
using Pallasite.Tests;

namespace Game.Tests;

/// <summary>The Fugitive's Cape at a kill (docs/design/items/special-slots.md)</summary>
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

    /// <summary>The verdict of the modes goes by the shown rank: a hidden negative one is hunted by no hostile one, and a free one is marked for him</summary>
    [Theory]
    [InlineData(EPvpMode.HOSTILE, false, true, false)]
    [InlineData(EPvpMode.HOSTILE, true, false, false)]
    [InlineData(EPvpMode.FREE, false, true, false)]
    [InlineData(EPvpMode.FREE, true, true, true)]
    public void TheModesJudge_TheShownRank(EPvpMode mode, bool worn, bool may, bool marked)
    {
        using var world = new TickWorld(0, 2, firstPlayerId: 10, settings: new Dictionary<string, string?> { ["Game:Pvp:Modes"] = "true" });
        var (victim, hunter) = (world.Players[0], world.Players[1]);
        foreach (var player in world.Players)
        {
            player.Player.Level = 30;
            player.RefreshPvpMode();
        }

        victim.AddAlignment(-5000);
        hunter.ChoosePvpMode((int)mode).Should().BeTrue();
        if (worn) victim.OverrideSpecialGains(new SpecialGains { HideRank = true });

        var allowed = world.Get<PvpManager>().CanAttack(hunter, victim, out var marks);

        (allowed, marks).Should().Be((may, marked));
    }
}
