using System.Diagnostics;
using System.Text;
using AwesomeAssertions;
using Pallasite.API.Core.Models;
using Pallasite.Game.Content;
using Pallasite.Game.Quest.Scripts;
using Pallasite.Tests;
using Xunit;

namespace Game.Tests;

/// <summary>The arrows of the quests cost nothing at rest: a person who is on another map is one lookup, and nothing is worked out until something changed</summary>
public sealed class QuestArrowCostTests(ITestOutputHelper output)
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

    /// <summary>A hundred quests, one after the other: a kill that one of them counts, once a second, is no reason to ask the other 99 whether they are offered</summary>
    [Fact]
    public void AKillThatOneOfAHundredQuestsCounts_AllocatesNothingForTheArrowsOfTheOthers()
    {
        const int Quests = 100, Seconds = 1000;
        using var world = new TickWorld(mobs: 0, players: 1);
        var player = world.Players[0];
        var quests = new ScriptQuest[Quests];
        for (var i = 0; i < Quests; i++)
        {
            var report = new ContentReport();
            var text = $$"""
                // One of a hundred.
                quest hunt_{{i}} "Caça" | "Hunt"
                npc captain = 20355
                monster wolf = 102
                start {
                    from captain
                    after hunt_{{(i + 1) % Quests}}
                    if level >= 1
                    offer {
                        captain: "Vai." | "Go."
                    }
                }
                step field {
                    goal wolves: kill 10 wolf "Lobos" | "Wolves"
                    on talk captain {
                        if done {
                            finish {
                                yang 1
                            }
                        }
                    }
                }
                """;
            var script = ScriptCompiler.Read($"hunt_{i}.quest", Encoding.UTF8.GetBytes(text), report)?.Script;
            script.Should().NotBeNull(report.ToText());
            var state = new QuestState($"hunt_{i}");
            state.Changed += _ => player.QuestChanges++; // as the quest manager does
            quests[i] = new ScriptQuest(state, player, script!);
            quests[i].Init();
            player.Quests[$"file:hunt_{i}"] = quests[i];
        }

        quests[0].State.SetName("field");
        void Second() { foreach (var quest in quests) quest.TickArrow(); }
        for (var i = 0; i < 20; i++) Second();

        var bytes = 0L;
        for (var i = 1; i <= 100; i++)
        {
            quests[0].State.SetFlag("wolves", i % 10);
            bytes += AllocationProbe.Bytes(Second);
        }

        var clock = new Stopwatch();
        for (var i = 1; i <= Seconds; i++)
        {
            quests[0].State.SetFlag("wolves", i % 10);
            clock.Start();
            Second();
            clock.Stop();
        }

        output.WriteLine($"{Quests} quests: {clock.Elapsed.TotalMicroseconds / Seconds:F1} us and {bytes / 100} bytes a second for a player who hunts");
        bytes.Should().Be(0);
    }
}
