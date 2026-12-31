using AwesomeAssertions;
using Pallasite.API.Features;
using Pallasite.API.Game.Types.Combat;
using Pallasite.API.Packets;
using Pallasite.Game;
using Pallasite.Game.Dungeons;
using Pallasite.Game.Features;
using Pallasite.Game.World;
using Pallasite.Game.World.Entities;
using Pallasite.Tests;

namespace Game.Tests;

/// <summary>The true one among false ones, and a phase with a clock (docs/design/dungeons/instances.md section 5)</summary>
public sealed partial class DungeonPhaseTests
{
    private static string Places(params int[] xs) => string.Join(", ", xs.Select(x => $"{{ \"x\": {x}, \"y\": 500 }}"));

    private static string Stones(string extra = "", params int[] xs) =>
        $$"""
        { "at": { "x": 500, "y": 500 }, "trueOne": { "monster": 42, "places": [ {{Places(xs.Length > 0 ? xs : [500, 505, 510, 515, 520, 525, 530])}} ],
          "sayFalse": { "pt": "Era falsa.", "en": "It was a false one." } }, "until": { "killed": "true" }{{extra}} }
        """;

    private static int Heard(PlayerEntity player, string part) =>
        ((FakeConnection)player.Connection).Packets!.OfType<ChatOutcoming>().Count(c => c.Message.Contains(part, StringComparison.Ordinal));

    private static IEnumerable<string> Said(PlayerEntity player) =>
        ((FakeConnection)player.Connection).Packets!.OfType<ChatOutcoming>().Select(c => c.Message);

    private static int Lost(PlayerEntity player) => Heard(player, "dungeon is lost") + Heard(player, "foi perdida");

    private static int FalseLines(PlayerEntity player) => Heard(player, "It was a false one.") + Heard(player, "Era falsa.");

    private (DungeonRun Run, Map Copy, PlayerEntity Player) Floor(string phase, int seed = 1, TimeSpan? noAct = null)
    {
        var (run, copy) = Make(File($"\"timeLimitSeconds\": 3600, \"phases\": [ {phase} ]"), seed, noAct);
        var player = Player(copy);
        Step(run);
        return (run, copy, player);
    }

    [Fact]
    public void TheTrueOne_EndsThePhase_NeverBefore_AndTheOthersGo()
    {
        var seen = new HashSet<int>();
        for (var seed = 1; seed <= 200 && seen.Count < 7; seed++)
        {
            // 20 cells from each other: a monster is put up to 5 cells from its place, by a draw of the map that no seed fixes
            var (run, copy, player) = Floor(Stones("", 500, 520, 540, 560, 580, 600, 620), seed);
            run.Alive.Should().Be(7);
            var off = (run.TrueOne!.PositionX - (int)copy.Position.X) / 100 - 500;
            var place = (off + 10) / 20;
            (off - 20 * place).Should().BeInRange(-5, 5, "the monster tells its place");
            if (!seen.Add(place)) continue;

            // every false one first, one at a time, in one order or the other
            var others = run.AliveMonsters.Where(m => m != run.TrueOne).OrderBy(m => m.PositionX * (seed % 2 == 0 ? 1 : -1)).ToList();
            foreach (var other in others)
            {
                var lines = FalseLines(player);
                other.Die();
                Step(run);
                run.Now.Should().Be(DungeonRun.Stage.Fighting, "a false one ends nothing");
                FalseLines(player).Should().Be(lines + 1);
            }

            run.TrueOne.Die();
            Step(run);
            run.Now.Should().Be(DungeonRun.Stage.Won);
        }

        seen.Should().HaveCount(7, "each place can hold the true one");

        var (first, _, _) = Floor(Stones(), 7);
        first.TrueOne!.Die();
        Step(first);
        first.Now.Should().Be(DungeonRun.Stage.Won, "the true one can be the first to fall");
        first.Alive.Should().Be(0, "the others go");
    }

    [Fact]
    public void TheDraw_IsEven_AndAPlaceThatCouldNotBeFilledNeverHoldsIt()
    {
        var put = new[] { 0, 1, 2, 4, 5, 6, 7 }; // place 3 of 8 took nothing
        var count = new int[8];
        for (var seed = 1; seed <= 10_000; seed++) count[DungeonRun.Among(new Random(seed), put)]++;

        count[3].Should().Be(0);
        foreach (var place in put) count[place].Should().BeInRange(1300, 1600, "one in seven is 14.3 %");

        // and in a run: a place outside the map takes nothing
        for (var seed = 1; seed <= 30; seed++)
        {
            var (run, _, _) = Floor(Stones("", 500, 999_999), seed);
            run.Alive.Should().Be(1);
            run.TrueOne.Should().Be(run.AliveMonsters.Single());
        }
    }

    [Fact]
    public void TheTrueOneAndAFalseOne_InOneTick_AreAWinOnce_WithNoFalseLine()
    {
        var (run, _, player) = Floor(Stones());
        var wins = 0;
        run.OnWon = _ => wins++;

        run.AliveMonsters.First(m => m != run.TrueOne).Die();
        run.TrueOne!.Die();
        Step(run);
        Step(run);

        (run.Now, wins, FalseLines(player)).Should().Be((DungeonRun.Stage.Won, 1, 0));
    }

    [Fact]
    public void AtTheLimit_TheRunIsLost_AndTheCopyCloses()
    {
        var (run, copy, player) = Floor(Stones(", \"limitSeconds\": 30"));
        var wins = 0;
        run.OnWon = _ => wins++;
        Step(run, 29_000).Should().BeFalse("one second is left");

        Step(run, 1_100).Should().BeTrue();

        (copy.Closing, wins, Lost(player)).Should().Be((true, 0, 1));
    }

    [Fact]
    public void TheLastBlowInTheTickOfTheLimit_IsAWin()
    {
        var (run, copy, player) = Floor(Stones(", \"limitSeconds\": 30"));
        run.TrueOne!.Die();

        Step(run, 31_000).Should().BeFalse();

        (run.Now, copy.Closing, Lost(player)).Should().Be((DungeonRun.Stage.Won, false, 0));
    }

    [Theory]
    [InlineData(900, new[] { 15, 10, 5, 1 })]
    [InlineData(600, new[] { 10, 5, 1 })]
    [InlineData(90, new[] { 2, 1 })]
    [InlineData(30, new[] { 1 })]
    public void TheClockIsSaid_AtTheStart_AndWith10_5_And1MinutesLeft_ThoseThatFit(int limit, int[] minutes)
    {
        var (run, _, player) = Floor(Stones($", \"limitSeconds\": {limit}"));

        for (var second = 0; second < limit - 1; second++) Step(run, 1_000);

        Said(player).Where(m => m.Contains(" min", StringComparison.Ordinal))
            .Select(m => int.Parse(new string(m.Where(char.IsDigit).ToArray()), System.Globalization.CultureInfo.InvariantCulture))
            .Should().Equal(minutes);
    }

    private (MonsterEntity False, PlayerEntity Player, DungeonRun Run, Map Copy) OneFalse()
    {
        var (run, copy) = Make(File($$"""
            "timeLimitSeconds": 600, "phases": [ {{Stones().Replace("\"sayFalse\"", "\"falseGoesAtPercent\": 40, \"sayFalse\"")}} ]
            """));
        var player = Player(copy);
        Step(run);
        Step(run); // the monsters are on the map now
        return (run.AliveMonsters.First(m => m != run.TrueOne), player, run, copy);
    }

    [Fact]
    public void AFalseOne_GoesAtThePercentOfLifeLost_WithItsLine_AndTheTrueOneDoesNot()
    {
        var (stone, player, run, _) = OneFalse();
        run.NoDrops(stone).Should().BeTrue("no loot");
        player.ScaleAndCapExperience(1000, stone).Should().Be(0);
        run.NoDrops(run.TrueOne!).Should().BeFalse("the true one is as any monster");

        stone.Damage(player, EDamageType.NORMAL, (int)(stone.MaxHealth * 39 / 100));
        Step(run);
        (run.Alive, FalseLines(player)).Should().Be((7, 0), "39 % lost");

        stone.Damage(player, EDamageType.NORMAL, (int)(stone.MaxHealth / 100) + 1);
        run.TrueOne!.Damage(player, EDamageType.NORMAL, (int)(run.TrueOne.MaxHealth * 90 / 100));
        Step(run);

        (run.Alive, FalseLines(player), stone.Dead, run.Now).Should().Be((6, 1, false, DungeonRun.Stage.Fighting));
        run.AliveMonsters.Should().NotContain(stone).And.Contain(run.TrueOne);
        run.Kills.Should().Be(0, "it was not killed");
    }

    [Fact]
    public void AFalseOne_KilledInOneBlowBeyondThePercent_LeavesNothing_AndIsSaidOnce()
    {
        var (stone, player, run, _) = OneFalse();

        stone.Damage(player, EDamageType.NORMAL, 1_000_000);
        stone.Dead.Should().BeTrue();
        run.NoDrops(stone).Should().BeTrue();
        player.ScaleAndCapExperience(1000, stone).Should().Be(0);
        Step(run);
        Step(run);

        (run.Alive, FalseLines(player)).Should().Be((6, 1));
    }

    private sealed class Kills : IOn<MonsterKilled>
    {
        public int Count;
        public void On(in MonsterKilled e) => Count++;
    }

    [Fact]
    public void AFalseOne_ThatDiesOrGoes_CountsAsNoKill_AndIsNotedOnce()
    {
        var kills = new Kills();
        _tick.Get<GameEvents>().Add("test", kills);
        var (stone, player, run, _) = OneFalse();

        stone.Damage(player, EDamageType.NORMAL, 1_000_000);
        kills.Count.Should().Be(0, "a false one that is killed counts as one that goes");
        Step(run);

        var other = run.AliveMonsters.First(m => m != run.TrueOne);
        other.Damage(player, EDamageType.NORMAL, (int)(other.MaxHealth / 2));
        other.Watch.Should().BeNull("once noted, more blows note nothing");
        Step(run);

        run.TrueOne!.Damage(player, EDamageType.NORMAL, 1_000_000);
        kills.Count.Should().Be(1, "the true one is a kill");
    }

    [Fact]
    public void AWrongTrueOneOrLimit_IsRefused_WithItsReason()
    {
        const string at = "\"at\": { \"x\": 1, \"y\": 1 }";
        const string one = "{ \"x\": 1, \"y\": 1 }";
        static string True(int places) => $"\"trueOne\": {{ \"monster\": 42, \"places\": [ {string.Join(",", Enumerable.Repeat(one, places))} ] }}";
        const string killedTrue = "\"until\": { \"killed\": \"true\" }";
        const string spawn = "\"spawn\": [ { \"monster\": 42, \"x\": 1, \"y\": 1 } ]";

        foreach (var (phase, why) in new (string, string)[]
                 {
                     ($"{at}, {True(1)}, {killedTrue}", "2 to 12 places"),
                     ($"{at}, {True(13)}, {killedTrue}", "2 to 12 places"),
                     ($"{at}, {True(2)}, {spawn}, {killedTrue}", "beside trueOne"),
                     ($"{at}, {True(2)}, \"waves\": {{ {spawn}, \"everySeconds\": 5, \"maxAlive\": 5 }}, {killedTrue}", "beside trueOne"),
                     ($"{at}, {spawn}, {killedTrue}", "needs trueOne"),
                     ($"{at}, \"spawn\": [ {{ \"monster\": 42, \"places\": [ {one} ] }} ], \"until\": {{ \"killed\": \"all\" }}", "a spawn's places"),
                     ($"{at}, \"spawn\": [ {{ \"monster\": 42, \"places\": [ {one}, {one} ], \"backAfterSeconds\": 5 }} ], \"until\": {{ \"kills\": [1, 1] }}", "a spawn's places"),
                     ($"{at}, {spawn}, \"waves\": {{ \"spawn\": [ {{ \"monster\": 42, \"places\": [ {one}, {one} ] }} ], \"everySeconds\": 5, \"maxAlive\": 5 }}, \"until\": {{ \"kills\": [1, 1] }}", "places are for the lines of spawn"),
                     ($"{at}, {True(2)}, \"until\": {{ \"killed\": 42 }}", "ends by"),
                     ($"{at}, {True(2)}, {killedTrue}, \"thresholds\": [ {{ \"belowPercent\": 50, \"monster\": 43 }} ]", "no thresholds"),
                     ($"{at}, \"trueOne\": {{ \"monster\": 42, \"places\": [ {one}, {one} ], \"falseGoesAtPercent\": 100 }}, {killedTrue}", "falseGoesAtPercent is 1 to 99"),
                     ($"{at}, {spawn}, \"until\": {{ \"killed\": \"all\" }}, \"limitSeconds\": 29", "limitSeconds is 30 to 3600"),
                     ($"{at}, {spawn}, \"until\": {{ \"killed\": \"all\" }}, \"limitSeconds\": 3601", "limitSeconds is 30 to 3600"),
                 })
        {
            var act = () => DungeonFile.Parse("cave.json", File($"\"timeLimitSeconds\": 600, \"phases\": [ {{ {phase} }} ]"));
            act.Should().Throw<FatalLoadException>(why).Which.Message.Should().Contain(why);
        }

        DungeonFile.Parse("cave.json", File($"\"timeLimitSeconds\": 600, \"phases\": [ {{ {at}, {True(12)}, {killedTrue}, \"limitSeconds\": 3600 }} ]"));
    }

    [Fact]
    public void TheStart_ChecksTheMonsterAndTheGroundOfEveryPlace()
    {
        void Check(string monster, int x)
        {
            var manager = _tick.Get<DungeonManager>();
            manager.Set([DungeonFile.Parse("cave.json", File($$"""
                "timeLimitSeconds": 600,
                "phases": [ { "at": { "x": 500, "y": 500 }, "trueOne": { "monster": {{monster}}, "places": [ {{Places(500, x)}} ] }, "until": { "killed": "true" } } ]
                """))]);
            Validated(manager);
        }

        ((Action)(() => Check("42", 505))).Should().NotThrow();
        ((Action)(() => Check("42", 999_999))).Should().Throw<FatalLoadException>().Which.Message.Should().Contain("outside the map");
        ((Action)(() => Check("4999", 505))).Should().Throw<FatalLoadException>().Which.Message.Should().Contain("mob_proto");
    }

    [Fact]
    public void AFalseOne_GoesAtItsPercent_AlsoByAFireWithNobodyBehindIt()
    {
        var (stone, player, run, copy) = OneFalse();
        stone.Damage(player, EDamageType.NORMAL, (int)(stone.MaxHealth * 39 / 100));
        var burner = Player(copy);
        burner.Player.Id = 99;
        copy.DespawnEntity(burner);
        _tick.Tick(10);
        burner.Map.Should().BeNull("the giver is gone");
        stone.StartDamageOverTime(EDamageType.FIRE, burner, (int)(stone.MaxHealth / 50), 1, TimeSpan.FromSeconds(1)).Should().BeTrue();

        stone.UpdateStatus(_tick.NextContext(1000));
        Step(run);

        (run.Alive, FalseLines(player)).Should().Be((6, 1));
    }
}
