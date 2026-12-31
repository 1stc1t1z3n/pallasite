using AwesomeAssertions;
using Pallasite.Game;
using Pallasite.Game.Extensions;
using Pallasite.Game.Dungeons;

namespace Game.Tests;

/// <summary>Monsters that come back, line by line, and the limit at once (docs/design/dungeons/dungeon-pieces.md, P3 and tests 12 and 12b)</summary>
public sealed partial class DungeonPhaseTests
{
    private static int Count(DungeonRun run, uint vnum) => run.AliveMonsters.Count(m => m.Proto.Id == vnum);

    [Fact]
    public void EachLineComesBackAtItsOwnTime_AGroupOnlyAfterItsLast_AndNothingAfterTheEnd()
    {
        var (run, copy) = Make(File("""
            "timeLimitSeconds": 3600,
            "phases": [ { "at": { "x": 500, "y": 500 }, "until": { "kills": [9, 9] }, "limitSeconds": 3600,
                          "spawn": [ { "group": 7, "x": 500, "y": 500, "backAfterSeconds": 30 }, { "monster": 43, "x": 505, "y": 500, "backAfterSeconds": 10 } ] } ]
            """));
        var player = Player(copy);
        Step(run);
        (Count(run, 42), Count(run, 43)).Should().Be((4, 1));
        MoveAway(player, copy);

        foreach (var m in run.AliveMonsters.Where(m => m.Proto.Id == 42).Take(3).Concat(run.AliveMonsters.Where(m => m.Proto.Id == 43)).ToList()) m.Die();
        Step(run, 8_000);
        Count(run, 43).Should().Be(0, "10 s are not over");
        Step(run, 3_000);
        (Count(run, 42), Count(run, 43)).Should().Be((1, 1), "the lone one is back; the group has one alive and waits");
        var back = run.AliveMonsters.Single(m => m.Proto.Id == 43);
        (run.NoDrops(back), back.CalledOrEmpty).Should().Be((false, false), "what comes back is an ordinary monster");
        for (var i = 0; i < 60; i++) Step(run, 1_000);
        Count(run, 42).Should().Be(1, "the time of the group begins at its last one");

        run.AliveMonsters.Single(m => m.Proto.Id == 42).Die();
        for (var i = 0; i < 28; i++) Step(run, 1_000);
        Count(run, 42).Should().Be(0);
        for (var i = 0; i < 3; i++) Step(run, 1_000);
        (Count(run, 42), Count(run, 43)).Should().Be((4, 1), "never more than the line put");

        foreach (var m in run.AliveMonsters.Where(m => m.Proto.Id == 42).ToList()) m.Die(); // the ninth kill
        Step(run);
        run.Now.Should().Be(DungeonRun.Stage.Won);
        for (var i = 0; i < 60; i++) Step(run, 1_000);
        run.Alive.Should().Be(0, "nothing comes after the end");
    }

    [Fact]
    public void ALineThatDoesNotSay_IsPutOnce()
    {
        var (run, copy) = Make(File("""
            "timeLimitSeconds": 3600,
            "phases": [ { "at": { "x": 500, "y": 500 }, "until": { "killed": 43 },
                          "spawn": [ { "monster": 42, "x": 500, "y": 500 }, { "monster": 43, "x": 505, "y": 500 } ] } ]
            """));
        Player(copy);
        Step(run);
        run.AliveMonsters.Single(m => m.Proto.Id == 42).Die();
        for (var i = 0; i < 20; i++) Step(run, 1_000);
        run.Alive.Should().Be(1);
    }

    [Fact]
    public void AWrongComingBack_IsRefused_WithItsReason()
    {
        const string at = "\"at\": { \"x\": 1, \"y\": 1 }";
        static string Line(int back, uint vnum = 42) => $"{{ \"monster\": {vnum}, \"x\": 1, \"y\": 1, \"backAfterSeconds\": {back} }}";

        foreach (var (phase, why) in new (string, string)[]
                 {
                     ($"{at}, \"spawn\": [ {Line(0)} ], \"until\": {{ \"kills\": [1, 1] }}", "backAfterSeconds is 1 to 3600"),
                     ($"{at}, \"spawn\": [ {Line(3601)} ], \"until\": {{ \"kills\": [1, 1] }}", "backAfterSeconds is 1 to 3600"),
                     ($"{at}, \"spawn\": [ {Line(10)} ], \"until\": {{ \"killed\": \"all\" }}", "come back"),
                     ($"{at}, \"spawn\": [ {Line(10)} ], \"until\": {{ \"killed\": 42 }}", "come back"),
                     ($"{at}, \"spawn\": [ {Line(10)} ], \"until\": {{ \"kills\": [1, 1] }}", "needs limitSeconds"),
                     ($"{at}, \"waves\": {{ \"spawn\": [ {Line(10)} ], \"everySeconds\": 5, \"maxAlive\": 5 }}, \"until\": {{ \"kills\": [1, 1] }}", "lines of spawn"),
                 })
        {
            var act = () => DungeonFile.Parse("cave.json", File($"\"timeLimitSeconds\": 600, \"phases\": [ {{ {phase} }} ]"));
            act.Should().Throw<FatalLoadException>(why).Which.Message.Should().Contain(why);
        }

        DungeonFile.Parse("cave.json", File($"\"timeLimitSeconds\": 600, \"phases\": [ {{ {at}, \"spawn\": [ {Line(1)}, {Line(3600, 43)} ], \"limitSeconds\": 60, \"until\": {{ \"killed\": 44 }} }} ]")
            .Replace("\"killed\": 44", "\"kills\": [500, 500]"));
    }

    [Theory]
    [InlineData(null, 61, 1)]
    [InlineData(300, 61, 0)]
    [InlineData(300, 301, 1)]
    [InlineData(300, 61, 0, 300)] // the number of the copies together holds one copy of it
    [InlineData(300, 61, 1, 299)]
    public void TheLimitAtOnce_IsAnOptionOfTheServer_ReadByTheCheckToo(int? option, int monsters, int exit, int? ofCopies = null)
    {
        var folder = Directory.CreateTempSubdirectory("dungeon");
        try
        {
            var settings = Path.Combine(folder.FullName, "settings.txt");
            var copies = ofCopies is null ? "" : $", \"MaxMonstersOfCopies\": {ofCopies}";
            System.IO.File.WriteAllText(settings, option is null ? "{}" : $"{{ \"Game\": {{ \"Dungeons\": {{ \"MaxMonstersAtOnce\": {option}{copies} }} }} }}");
            var file = Path.Combine(folder.FullName, "cave.json");
            System.IO.File.WriteAllText(file, File($"\"timeLimitSeconds\": 600, \"phases\": [ {{ \"at\": {{ \"x\": 500, \"y\": 500 }}, \"spawn\": [ {Spawn(monsters)} ], \"until\": {{ \"killed\": \"all\" }} }} ]"));

            using var output = new StringWriter();
            ContentCommands.TryRun(["--check-dungeons", file, "--settings", settings], output, TextWriter.Null).Should().Be(exit, output.ToString());
        }
        finally
        {
            folder.Delete(true);
        }
    }

    [Fact]
    public void TheStart_CountsAGroupAgainstTheOption_AndRefusesAnEndThatAReturningGroupBringsBack()
    {
        void Check(string spawn, string until)
        {
            var manager = _tick.Get<DungeonManager>();
            manager.Set([DungeonFile.Parse("cave.json", File($"\"timeLimitSeconds\": 600, \"phases\": [ {{ \"at\": {{ \"x\": 500, \"y\": 500 }}, \"spawn\": [ {spawn} ], \"limitSeconds\": 600, \"until\": {until} }} ]"))]);
            Validated(manager);
        }

        const string sixteen = "{ \"group\": 7, \"x\": 500, \"y\": 500, \"count\": 16 }"; // 64 monsters
        ((Action)(() => Check(sixteen, "{ \"killed\": \"all\" }"))).Should().Throw<FatalLoadException>().Which.Message.Should().Contain("at most 60");
        _tick.Get<Microsoft.Extensions.Options.IOptions<GameOptions>>().Value.Dungeons.MaxMonstersAtOnce = 64;
        ((Action)(() => Check(sixteen, "{ \"killed\": \"all\" }"))).Should().NotThrow();

        ((Action)(() => Check("{ \"group\": 7, \"x\": 500, \"y\": 500, \"backAfterSeconds\": 10 }", "{ \"killed\": 42 }")))
            .Should().Throw<FatalLoadException>().Which.Message.Should().Contain("brings back");
        ((Action)(() => Check("{ \"monster\": 42, \"x\": 500, \"y\": 500, \"backAfterSeconds\": 10 }", "{ \"kills\": [50, 50] }")))
            .Should().NotThrow("kills that come back can end it");

        ((Action)(() =>
        {
            var manager = _tick.Get<DungeonManager>();
            manager.Set([DungeonFile.Parse("cave.json", File(""" "timeLimitSeconds": 600, "phases": [ { "at": { "x": 500, "y": 500 }, "trueOne": { "monster": 42, "places": [ { "x": 500, "y": 500 }, { "x": 510, "y": 500 } ] }, "spawn": [ { "group": 7, "x": 500, "y": 500 } ], "until": { "killed": "true" } } ] """))]);
            Validated(manager);
        })).Should().Throw<FatalLoadException>().Which.Message.Should().Contain("holds the monster of the true one");
    }

    private void MoveAway(Pallasite.Game.World.Entities.PlayerEntity player, Pallasite.Game.World.Map copy) => MoveTo(player, copy, 300, 300);

    private void MoveTo(Pallasite.Game.World.Entities.PlayerEntity player, Pallasite.Game.World.Map copy, int atX, int atY)
    {
        var (x, y) = Corner(copy, atX, atY);
        player.Move(x, y);
        _tick.Tick();
    }

    private const string TwoLines = """
        "timeLimitSeconds": 3600,
        "phases": [ { "at": { "x": 500, "y": 500 }, "until": { "kills": [900, 900] }, "limitSeconds": 3600,
                      "spawn": [ { "monster": 42, "x": 500, "y": 500, "count": 2, "backAfterSeconds": 10 }, { "monster": 43, "x": 540, "y": 500, "backAfterSeconds": 10 } ] } ]
        """;

    [Fact]
    public void ALineDoesNotComeBackOnTopOfAPlayer_ButNoPlayerHoldsItBackForEver()
    {
        var (run, copy) = Make(File(TwoLines));
        var player = Player(copy);
        Step(run);
        MoveTo(player, copy, 500, 500); // the point of the first line
        foreach (var monster in run.AliveMonsters.ToList()) monster.Die();

        for (var i = 0; i < 12; i++) Step(run, 1_000);
        (Count(run, 42), Count(run, 43)).Should().Be((0, 1), "somebody stands on the point of the first");
        for (var i = 0; i < 12; i++) Step(run, 1_000);
        Count(run, 42).Should().Be(0, "it waits 5 s, up to 3 times");
        for (var i = 0; i < 4; i++) Step(run, 1_000);
        Count(run, 42).Should().Be(2, "then it is put anyway");
    }

    [Fact]
    public void WhatComesBackNeverGoesOverTheLimitAtOnce()
    {
        var (run, copy) = Make(File(TwoLines), most: 3);
        var player = Player(copy);
        Step(run);
        MoveAway(player, copy);
        foreach (var monster in run.AliveMonsters.Where(m => m.Proto.Id == 42).ToList()) monster.Die();
        var called = copy.SpawnMonster(43, 540, 540)!;
        run.Called(called); // what a boss calls takes room too

        for (var i = 0; i < 20; i++) Step(run, 1_000);
        (Count(run, 42), run.Alive).Should().Be((0, 2), "a line of two does not fit: it waits");
        called.Die();
        for (var i = 0; i < 6; i++) Step(run, 1_000);
        (Count(run, 42), run.Alive).Should().Be((2, 3));
    }
}
