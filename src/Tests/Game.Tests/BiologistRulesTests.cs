using AwesomeAssertions;
using Pallasite.API.Game.Types.Items;
using Pallasite.Game.Biologist;
using Xunit;

namespace Game.Tests;

public class BiologistRulesTests
{
    private const string TwoSteps = """
        { "npc": 1, "elixir": 9, "steps": [
            { "level": 30, "piece": 10, "count": 3, "stone": 11, "box": 12, "bonus": [ { "apply": "MOV_SPEED", "value": 10 } ] },
            { "level": 40, "piece": 20, "count": 2, "stone": 21, "choices": [ { "bonuses": [ { "apply": "MAX_HP", "value": 1000 } ] }, { "bonuses": [ { "apply": "DEF_GRADE_BONUS", "value": 120 } ] } ] } ] }
        """;

    private static BiologistFile Parse(string text)
    {
        BiologistFile.TryParse(text, out var file, out var error).Should().BeTrue(error);
        return file;
    }

    [Theory]
    [InlineData(1, 60, true)]
    [InlineData(60, 60, true)]
    [InlineData(61, 60, false)]
    [InlineData(61, 90, true)]
    [InlineData(90, 90, true)]
    [InlineData(91, 90, false)]
    [InlineData(100, 100, true)]
    public void APiece_IsAcceptedWhenTheRollIsNotAboveTheChance(int roll, int percent, bool accepted) =>
        BiologistRules.Accepted(roll, percent).Should().Be(accepted);

    [Fact]
    public void TheChances_AndTheWait_AreTheSuggestedOnesWhenTheFileSaysNothing()
    {
        var file = Parse(TwoSteps);

        BiologistRules.Percent(file, elixir: false).Should().Be(60);
        BiologistRules.Percent(file, elixir: true).Should().Be(90);
        BiologistRules.WaitSeconds(file, file.Steps[0]).Should().Be(22 * 3600);
    }

    [Fact]
    public void AStepsOwnWait_ReplacesTheFiles()
    {
        var file = Parse("""{ "npc": 1, "waitHours": 10, "steps": [ { "level": 1, "piece": 2, "count": 1, "waitHours": 0.5 }, { "level": 1, "piece": 3, "count": 1 } ] }""");

        (BiologistRules.WaitSeconds(file, file.Steps[0]), BiologistRules.WaitSeconds(file, file.Steps[1])).Should().Be((1800, 36000));
    }

    [Theory]
    [InlineData("", 1, 0)]
    [InlineData("open", 1, 0)]
    [InlineData("open", 2, 1)]
    [InlineData("open", 3, 2)]
    [InlineData("open", 9, 2)]
    [InlineData("done", 3, 2)]
    public void TheDoneSteps_AreTheOnesBeforeTheOpenOne(string state, int open, int expected) =>
        BiologistRules.DoneSteps(state, open, 2).Should().Be(expected);

    [Theory]
    [InlineData("", 1, 0, 0, 0, 0)]
    [InlineData("open", 1, 0, 0, 0, 0)] // the first step is open: nothing is given yet
    [InlineData("open", 2, 0, 10, 0, 0)] // the first is done: its movement speed
    [InlineData("done", 3, 1, 10, 1000, 0)] // both done, the first option of the second
    [InlineData("done", 3, 2, 10, 0, 120)] // the second option
    [InlineData("done", 3, 0, 10, 0, 0)] // no pick saved: nothing, never a guess
    [InlineData("done", 3, 7, 10, 0, 0)] // a pick the file no longer has
    public void TheLastingBonuses_ComeFromTheStateAndTheFlagsAlone(string state, int step, int pick, int speed, int life, int defence)
    {
        var file = Parse(TwoSteps);
        var flags = new Dictionary<string, int> { [BiologistRules.StepFlag] = step, [BiologistRules.ChoiceFlag(2)] = pick };

        var sums = BiologistRules.Bonuses(file, state, f => flags.GetValueOrDefault(f)).GroupBy(b => b.Type).ToDictionary(g => g.Key, g => g.Sum(b => b.Value));

        (sums.GetValueOrDefault(EApplyType.MOV_SPEED), sums.GetValueOrDefault(EApplyType.MAX_HP), sums.GetValueOrDefault(EApplyType.DEF_GRADE_BONUS)).Should().Be((speed, life, defence));
    }

    [Theory]
    [InlineData(1, 0, 1)]
    [InlineData(60, 0, 1)]
    [InlineData(61, 0, 2)]
    [InlineData(3600, 1, 0)]
    [InlineData(3601, 1, 1)]
    [InlineData(79200, 22, 0)]
    public void TheTimeLeft_IsRoundedUpToTheMinute(int seconds, int hours, int minutes) =>
        BiologistRules.Left(seconds).Should().Be((hours, minutes));

    [Fact]
    public void TheTimeFlag_CountsSecondsFromTheEpoch() =>
        BiologistRules.Seconds(BiologistRules.Epoch.AddSeconds(90)).Should().Be(90);

    [Theory]
    [InlineData("""{ "npc": 1, "steps": [] }""")] // no step
    [InlineData("""{ "steps": [ { "level": 1, "piece": 2, "count": 1 } ] }""")] // no NPC
    [InlineData("""{ "npc": 1, "steps": [ { "level": 0, "piece": 2, "count": 1 } ] }""")] // level
    [InlineData("""{ "npc": 1, "steps": [ { "level": 5, "piece": 2, "count": 1 }, { "level": 4, "piece": 3, "count": 1 } ] }""")] // levels go down
    [InlineData("""{ "npc": 1, "steps": [ { "level": 1, "piece": 0, "count": 1 } ] }""")] // no piece
    [InlineData("""{ "npc": 1, "steps": [ { "level": 1, "piece": 2, "count": 0 } ] }""")] // count
    [InlineData("""{ "npc": 1, "acceptedPercent": 70, "acceptedWithElixirPercent": 60, "steps": [ { "level": 1, "piece": 2, "count": 1 } ] }""")] // the elixir lowers it
    [InlineData("""{ "npc": 1, "acceptedPercent": 101, "steps": [ { "level": 1, "piece": 2, "count": 1 } ] }""")] // percent
    [InlineData("""{ "npc": 1, "waitHours": -1, "steps": [ { "level": 1, "piece": 2, "count": 1 } ] }""")] // wait
    [InlineData("""{ "npc": 1, "steps": [ { "level": 1, "piece": 2, "count": 1, "stoneFrom": [ 5 ] } ] }""")] // monsters of a stone that is none
    [InlineData("""{ "npc": 1, "steps": [ { "level": 1, "piece": 2, "count": 1, "bonus": [ { "apply": "MOV_SPEED", "value": 1 } ], "choices": [ { "bonuses": [ { "apply": "MAX_HP", "value": 1 } ] }, { "bonuses": [ { "apply": "MAX_SP", "value": 1 } ] } ] } ] }""")] // both
    [InlineData("""{ "npc": 1, "steps": [ { "level": 1, "piece": 2, "count": 1, "choices": [ { "bonuses": [ { "apply": "MAX_HP", "value": 1 } ] } ] } ] }""")] // one option is no choice
    [InlineData("""{ "npc": 1, "steps": [ { "level": 1, "piece": 2, "count": 1, "bonus": [ { "apply": "NOT_AN_APPLY", "value": 1 } ] } ] }""")] // a name the game does not have
    [InlineData("""{ "npc": 1, "steps": [ { "level": 1, "piece": 2, "count": 1, "bonus": [ { "apply": "MANASHIELD", "value": 1 } ] } ] }""")] // the server's own type
    [InlineData("""{ "npc": 1, "steps": [ { "level": 1, "piece": 2, "count": 1, "bonus": [ { "apply": "MAX_HP", "value": 0 } ] } ] }""")] // a bonus of 0
    [InlineData("""{ "npc": 1, "elixir": 2, "steps": [ { "level": 1, "piece": 2, "count": 1 } ] }""")] // the elixir is the piece
    [InlineData("""{ "npc": 1, "steps": [ { "level": 1, "piece": 2, "count": 1 }, { "level": 1, "piece": 2, "count": 1 } ] }""")] // a piece twice
    [InlineData("""{ "npc": 1, "nonsense": 1, "steps": [ { "level": 1, "piece": 2, "count": 1 } ] }""")] // a name nobody reads
    public void ABadFile_IsRefusedAtTheStart(string text) =>
        BiologistFile.TryParse(text, out _, out var error).Should().BeFalse(error);

    private static string Choices(string label) => "{ \"npc\": 1, \"steps\": [ { \"level\": 1, \"piece\": 2, \"count\": 1, \"stone\": 3, \"choices\": [ { \"label\": \"" + label + "\", \"bonuses\": [ { \"apply\": \"MAX_HP\", \"value\": 1 } ] }, { \"bonuses\": [ { \"apply\": \"MAX_SP\", \"value\": 1 } ] } ] } ] }";

    [Theory]
    [InlineData("A;B")]
    [InlineData("A|B")]
    [InlineData("A]")]
    [InlineData("0123456789012345678901234567890")]
    public void ALabelThatTheChoicePageCannotShow_IsRefusedAtTheStart(string label) =>
        BiologistFile.TryParse(Choices(label), out _, out var error).Should().BeFalse(error);

    [Fact]
    public void ALabelOfThirtyCharacters_IsAccepted() =>
        BiologistFile.TryParse(Choices("012345678901234567890123456789"), out _, out var error).Should().BeTrue(error);

    [Fact]
    public void ChoicesAreAskedWithTheStone_SoAStepWithChoicesAndNoStoneIsRefused() =>
        BiologistFile.TryParse(Choices("A").Replace("\"stone\": 3, ", "", StringComparison.Ordinal), out _, out var error).Should().BeFalse(error);

    [Fact]
    public void TheDropChances_DefaultToOurChoice()
    {
        var step = Parse("""{ "npc": 1, "steps": [ { "level": 1, "piece": 2, "count": 1, "stone": 3 } ] }""").Steps[0];

        (step.DropPercent, step.StonePercent).Should().Be((5.0, 1.0));
    }
}
