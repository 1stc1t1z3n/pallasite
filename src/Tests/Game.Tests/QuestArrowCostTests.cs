using AwesomeAssertions;
using Pallasite.Tests;
using Xunit;

namespace Game.Tests;

/// <summary>The arrows of the quests cost nothing at rest: a person who is on another map is one lookup, and nothing is worked out until something changed</summary>
public sealed class QuestArrowCostTests
{
    [Fact]
    public void AHundredPasses_WithThePersonAbsent_AllocateNothing_SoNoEntityIsWalked()
    {
        using var world = new TickWorld(mobs: 300, players: 1);
        var quests = world.GiveAwayQuests(5);
        foreach (var quest in quests) quest.TickArrow(); // the first look: the lookups, the first sends
        for (var i = 0; i < 20; i++) foreach (var quest in quests) quest.TickArrow();

        var bytes = AllocationProbe.Bytes(() =>
        {
            for (var i = 0; i < 100; i++)
                foreach (var quest in quests) quest.TickArrow();
        });

        bytes.Should().Be(0, "a walk of the map's entities (an enumerator of a list behind an interface) would allocate on each pass");
    }
}
