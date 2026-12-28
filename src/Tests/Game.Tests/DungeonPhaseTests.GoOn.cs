using Pallasite.Game;
using AwesomeAssertions;
using Pallasite;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Core.Models;
using Pallasite.Game.Dungeons;
using Pallasite.Game.Quest;
using Pallasite.Game.World;
using Pallasite.Game.World.Entities;

namespace Game.Tests;

/// <summary>A floor where the players say when to go on (dungeon-pieces.md, P6 and tests 20 to 21b), and rising where one fell in a run that allows it</summary>
public sealed partial class DungeonPhaseTests
{
    private const string RestPhase = """{ "at": { "x": 500, "y": 500 }, "restSeconds": 600, "goOn": { "npc": 42, "x": 510, "y": 500, "minLevel": 40 } }""";

    private static string Floor(int at = 500) => $$"""{ "at": { "x": {{at}}, "y": {{at}} }, "spawn": [ {{Spawn(1, at, at)}} ], "until": { "killed": "all" } }""";

    /// <summary>A copy that begins on the rest floor, before a floor somewhere else</summary>
    private (DungeonRun Run, Map Copy) OnTheRestFloor(TimeSpan? noAct = null) =>
        Make(File($$""" "timeLimitSeconds": 3600, "phases": [ {{RestPhase}}, {{Floor(450)}} ] """), noAct: noAct);

    [Fact]
    public void OneOfTheLevelSays_AndEverybodyGoesUp_AlsoTheLowOnes()
    {
        var (run, copy) = OnTheRestFloor();
        var high = Player(copy, 40);
        var low = Player(copy, 10);
        Step(run);
        _tick.Tick();

        (run.Now, run.Alive).Should().Be((DungeonRun.Stage.Resting, 0));
        var npc = run.GoOnNpc;
        npc.Should().NotBeNull("the NPC of the rest stands there");

        run.SaidGoOn(high);
        Step(run);

        (run.Phase, run.Now).Should().Be((1, DungeonRun.Stage.Fighting));
        (low.PositionX, low.PositionY).Should().Be(Corner(copy, 450, 450));
        run.GoOnNpc.Should().BeNull();
        _tick.Tick();
        copy.GetEntity(npc!.Vid).Should().BeNull("and the NPC is gone");
    }

    [Fact]
    public void OneBelowTheLevel_IsToldWhichIsNeeded_AndNothingHappens()
    {
        var (run, copy) = OnTheRestFloor();
        var low = Player(copy, 39);
        Step(run);
        var before = Heard(low, "40");

        run.TalkGoOn(low);
        run.SaidGoOn(low);
        Step(run);

        (Heard(low, "40") - before).Should().Be(1, "he reads which level is needed");
        (run.Phase, run.Now).Should().Be((0, DungeonRun.Stage.Resting));
    }

    [Fact]
    public void TheDead_CannotSay()
    {
        var (run, copy) = OnTheRestFloor();
        var high = Player(copy, 40);
        Step(run);
        high.Die();

        run.SaidGoOn(high);
        Step(run);

        (run.Phase, run.Now).Should().Be((0, DungeonRun.Stage.Resting));
    }

    [Fact]
    public void AtTheTime_WithOneOfTheLevelInside_AllGoUp()
    {
        var (run, copy) = OnTheRestFloor();
        Player(copy, 40);
        Step(run);

        Step(run, 599_000);
        (run.Phase, run.Now).Should().Be((0, DungeonRun.Stage.Resting));
        Step(run, 2_000).Should().BeFalse();

        (run.Phase, run.Now).Should().Be((1, DungeonRun.Stage.Fighting));
    }

    [Fact]
    public void AtTheTime_WithNobodyOfTheLevel_TheCopyCloses_AndItWasSaidAtTheStart()
    {
        var (run, copy) = OnTheRestFloor();
        var low = Player(copy, 10);
        Step(run);
        Heard(low, "40").Should().Be(1, "said when the rest begins");

        Step(run, 601_000).Should().BeTrue();

        copy.Closing.Should().BeTrue();
    }

    [Fact]
    public void TheRest_IsNotCountedForThePrize_AndNobodyActingDoesNotCloseIt()
    {
        var (run, copy) = OnTheRestFloor(noAct: TimeSpan.FromSeconds(200));
        var player = Player(copy, 40);
        Step(run);

        Step(run, 400_000).Should().BeFalse("nobody acts in a rest");
        run.SaidGoOn(player);
        Step(run);

        (run.Phase, _tick.World.PlaceOf(player.Player.Id)!.PhasesRan).Should().Be((1, 0));
        Step(run, 150_000).Should().BeFalse("the count of acts begins with the floor");
    }

    /// <summary>Two rests before the floor, and a player of the level with the question of the first one open</summary>
    private (DungeonRun Run, Map Copy, PlayerEntity Player) Asked()
    {
        var (run, copy) = Make(File($$""" "timeLimitSeconds": 3600, "phases": [ {{RestPhase}}, {{RestPhase}}, {{Floor(450)}} ] """));
        var player = Player(copy, 40);
        player.Quests[typeof(InternalQuest).FullName!] = new InternalQuest(new QuestState(), player);
        Step(run);
        run.TalkGoOn(player);
        player.CurrentQuest.Should().NotBeNull("the question is open");
        return (run, copy, player);
    }

    private static void Yes(PlayerEntity player) => player.CurrentQuest?.Answer(0);

    [Fact]
    public void AYes_GoesOnByOneRest()
    {
        var (run, _, player) = Asked();

        Yes(player);
        Step(run);

        (run.Phase, run.Now).Should().Be((1, DungeonRun.Stage.Resting));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TheYesAndTheEndOfTheWait_InOneTick_MoveByExactlyOne(bool yesFirst)
    {
        var (run, _, player) = Asked();

        if (yesFirst) Yes(player);
        Step(run, 600_000);
        if (!yesFirst) Yes(player); // an answer to the rest that just ended
        Step(run);
        Step(run);

        (run.Phase, run.Now).Should().Be((1, DungeonRun.Stage.Resting));
    }

    [Theory]
    [InlineData("died")]
    [InlineData("left")]
    [InlineData("level")]
    public void AYesFromOneWhoMayNoLongerSay_ChangesNothing(string since)
    {
        var (run, _, player) = Asked();
        var quest = player.CurrentQuest!;

        if (since == "died") player.Die();
        else if (since == "left") _ = _tick.World.DespawnPlayerAsync(player);
        else player.SetPoint(EPoint.LEVEL, 39);
        _tick.Tick();
        quest.Answer(0);
        Step(run);

        (run.Phase, run.Now).Should().Be((0, DungeonRun.Stage.Resting));
    }

    [Fact]
    public void AClickWithTheQuestionOpen_IsToldSo()
    {
        var (run, _, player) = Asked();
        var before = Heard(player, "question you have open");

        run.TalkGoOn(player);

        (Heard(player, "question you have open") - before).Should().Be(1);
    }

    [Fact]
    public void AtTheTime_TheDeadOfTheLevelDoNotCount()
    {
        var (run, copy) = OnTheRestFloor();
        var high = Player(copy, 40);
        Player(copy, 10);
        Step(run);
        high.Die();

        Step(run, 601_000).Should().BeTrue();

        run.Phase.Should().Be(0);
    }

    [Fact]
    public void ARestFloor_IsRead_AndAWrongOneStopsTheStart()
    {
        var good = DungeonFile.Parse("cave.json", File($$""" "timeLimitSeconds": 600, "phases": [ {{RestPhase}}, {{Floor()}} ] """));
        good.PhaseList[0].GoOn!.MinLevel.Should().Be(40);

        const string At = """ "at": { "x": 1, "y": 1 }, """;
        const string Npc = """ "goOn": { "npc": 42, "x": 1, "y": 1 } """;
        foreach (var bad in new[]
                 {
                     $$"""{ {{At}} "restSeconds": 60, "spawn": [ { "monster": 42, "x": 1, "y": 1, "backAfterSeconds": 5 } ], {{Npc}} }, {{Floor()}} """,
                     $$"""{ {{At}} "restSeconds": 60, "goOn": { "npc": 42, "x": 1, "y": 1, "noClock": true } }, {{Floor()}} """,
                     $$"""{ {{At}} "restSeconds": 60, "until": { "kills": [1, 1] }, {{Npc}} }, {{Floor()}} """,
                     $$"""{ {{At}} "restSeconds": 60, "limitSeconds": 60, {{Npc}} }, {{Floor()}} """,
                     $$"""{ {{At}} {{Npc}} }, {{Floor()}} """,
                     $$"""{{Floor()}}, { {{At}} "restSeconds": 60, {{Npc}} } """,
                     $$"""{ {{At}} "restSeconds": 60, "goOn": { "npc": 0, "x": 1, "y": 1 } }, {{Floor()}} """,
                     $$"""{ {{At}} "restSeconds": 60 }, {{Floor()}} """,
                     $$"""{ {{At}} "goOn": { "npc": 42, "x": 1, "y": 1, "minLevel": 250, "noClock": true } }, {{Floor()}} """,
                 })
        {
            var act = () => DungeonFile.Parse("cave.json", File($$""" "timeLimitSeconds": 600, "phases": [ {{bad}} ] """));
            act.Should().Throw<FatalLoadException>(bad).Which.Message.Should().Contain("phases[");
        }
    }

    [Fact]
    public void InARunThatAllowsIt_TheDeadRiseWhereTheyFell_AfterTheSameWait_WithTheSameLife()
    {
        var (run, copy) = Make(File($$""" "timeLimitSeconds": 600, "deaths": 2, "riseOnTheSpot": true, "phases": [ {{Floor()}} ] """));
        var player = Player(copy);
        Step(run);
        var (x, y) = Corner(copy, 470, 480);
        MoveTo(player, copy, 470, 480);

        player.Die();
        player.Restart.Should().Be(player.StandardRestart, "the ordinary rule, with no place of its own");
        player.Respawn(false);
        player.Dead.Should().BeTrue("the ordinary wait");

        _tick.Tick(11_000);
        player.Respawn(false);

        player.Dead.Should().BeFalse();
        (player.PositionX, player.PositionY).Should().Be((x, y));
        player.GetPoint(EPoint.HP).Should().Be(50);
        player.ReviveProtected.Should().BeTrue("the ordinary short protection");
        run.DeathsOf(player.Player.Id).Should().Be(1, "a death is a death");

        player.Die();
        player.Restart.HereAllowed.Should().BeFalse("the deaths of the run still count");
    }
}
