using AwesomeAssertions;
using Pallasite.API;
using Pallasite.API.Game.Types.Entities;
using Pallasite.Tests;

namespace Game.Tests;

/// <summary>At the highest level no experience is taken and none is shown: the table still lists a cost for it, and the level up refuses</summary>
public class LastLevelExperienceTests
{
    [Fact]
    public async Task AtTheLastLevel_NoExperienceIsTaken_NoneIsShown_AndTheLevelStaysAsync()
    {
        using var world = new TickWorld(mobs: 0, players: 1);
        var experience = world.Get<IExperienceManager>();
        await ((ILoadable)experience).LoadAsync(TestContext.Current.CancellationToken);
        var player = world.Players[0];
        player.Player.Level = experience.MaxLevel;
        player.Player.Experience = 0;

        player.SetPoint(EPoint.EXPERIENCE, 5_000);
        player.AddPoint(EPoint.EXPERIENCE, 5_000);

        player.Player.Experience.Should().Be(0, "none is taken");
        player.GetPoint(EPoint.EXPERIENCE).Should().Be(0);
        player.GetPoint(EPoint.NEEDED_EXPERIENCE).Should().Be(0, "nothing is shown as missing");
        player.Player.Level.Should().Be(experience.MaxLevel);
    }

    [Fact]
    public async Task OneLevelBelowTheLast_ExperienceStillCountsAndPaysTheLastLevelAsync()
    {
        using var world = new TickWorld(mobs: 0, players: 1);
        var experience = world.Get<IExperienceManager>();
        await ((ILoadable)experience).LoadAsync(TestContext.Current.CancellationToken);
        var player = world.Players[0];
        var below = (byte)(experience.MaxLevel - 1);
        player.Player.Level = below;
        player.Player.Experience = 0;

        player.SetPoint(EPoint.EXPERIENCE, experience.GetNeededExperience(below));

        player.Player.Level.Should().Be(experience.MaxLevel);
        player.GetPoint(EPoint.EXPERIENCE).Should().Be(0);
    }
}
