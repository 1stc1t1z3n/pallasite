using AwesomeAssertions;
using NSubstitute;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.World;
using Pallasite.Game;
using Pallasite.Game.Dungeons;
using Pallasite.Game.World;
using Pallasite.Game.World.Entities;
using Pallasite.Tests;

namespace Game.Tests;

/// <summary>Life back in a fight, strength by how many stand, stones drawn at each return (docs/design/dungeons/dungeon-pieces.md, P18 to P20). The numbers are made up</summary>
public sealed partial class DungeonPhaseTests
{
    private void Monsters(params uint[] ids)
    {
        foreach (var id in ids)
        {
            _tick.Get<IMonsterManager>().GetMonster(id).Returns(new MonsterData { Id = id, Name = $"m{id}", TranslatedName = $"M{id}", Hp = 1000, Enchantments = new byte[6], Resists = new byte[11] });
        }
    }

    private static string Held(string stones, string rest) =>
        $"\"timeLimitSeconds\": 600, \"phases\": [ {{ \"at\": {{ \"x\": 500, \"y\": 500 }}, \"limitSeconds\": 600, \"spawn\": [ {{ \"monster\": 42, \"x\": 520, \"y\": 520 }}, {{ {stones}, \"x\": 522, \"y\": 520 }} ], {rest}, \"until\": {{ \"killed\": 42 }} }} ]";

    private const string Two = "\"monster\": 43, \"count\": 2";

    private static List<MonsterEntity> Of(DungeonRun run, uint id) => run.AliveMonsters.Where(m => m.Proto.Id == id && !m.Dead).ToList();

    [Theory]
    [InlineData("\"lifeBack\": [ { \"monster\": 42, \"percent\": 0, \"every\": 5 } ]", "percent 1 to 100")]
    [InlineData("\"lifeBack\": [ { \"monster\": 99, \"percent\": 5, \"every\": 5 } ]", "that the phase puts")]
    [InlineData("\"bossAids\": [ { \"monster\": 43, \"lifeBackSooner\": 5 } ]", "there is none")]
    [InlineData("\"bossAids\": [ { \"monster\": 43, \"strengthOf\": 1 } ]", "2 to 20")]
    [InlineData("\"bossAids\": [ { \"monster\": 43, \"strengthOf\": 6, \"fallen\": true } ]", "fallen is not for")]
    [InlineData("\"bossAids\": [ { \"monster\": 43, \"strengthOf\": 6 }, { \"monster\": 43, \"strengthOf\": 4 } ]", "one number")]
    public void AWrongLifeBackOrStrength_IsRefused(string rest, string why)
    {
        var act = () => DungeonFile.Parse("cave.json", File(Held(Two, rest)));

        act.Should().Throw<FatalLoadException>().Which.Message.Should().Contain(why);
    }

    [Theory]
    [InlineData("\"oneOf\": [43]", "2 to 8")]
    [InlineData("\"oneOf\": [43, 42]", "ends by")]
    [InlineData("\"monster\": 43, \"oneOf\": [43, 44]", "one of them")]
    public void AWrongDraw_IsRefused(string stones, string why)
    {
        var act = () => DungeonFile.Parse("cave.json", File(Held(stones, "\"restSeconds\": 0")));

        act.Should().Throw<FatalLoadException>().Which.Message.Should().Contain(why);
    }

    [Theory]
    [InlineData("\"wonSeconds\": 0,", "", "wonSeconds is 1 to 600")]
    [InlineData("\"monstersAtOnce\": 1501,", "", "monstersAtOnce is 1 to 1500")]
    [InlineData("\"monstersAtOnce\": 2,", "", "1 to 2")] // the file's own number, under the server's 60
    public void AWrongNumberOfTheFile_IsRefused(string top, string rest, string why)
    {
        var act = () => DungeonFile.Parse("cave.json", File(top + Held("\"monster\": 43, \"count\": 3", "\"restSeconds\": 0" + rest)));

        act.Should().Throw<FatalLoadException>().Which.Message.Should().Contain(why);
    }

    [Fact]
    public void MonstersAtOnceOfTheFile_AllowsMoreThanTheServersDefault()
    {
        var act = () => DungeonFile.Parse("cave.json", File("\"monstersAtOnce\": 100, " + Held("\"monster\": 43, \"count\": 80", "\"restSeconds\": 0")));

        act.Should().NotThrow();
        ((Action)(() => DungeonFile.Parse("cave.json", File("\"monstersAtOnce\": 1500, " + Held("\"monster\": 43, \"count\": 1400", "\"restSeconds\": 0"))))).Should().NotThrow("1500 is the ceiling");
    }

    [Theory]
    [InlineData(10, 5, 0, 24)]
    [InlineData(20, 5, 2, 2.8)] // two stones: every 20 - 2 x 5 = 10 s, 20 + 2 x 2 % and 4 of the band
    [InlineData(20, 15, 40, 100)] // never under a second, never over the whole life
    public void TheMostABossGetsBack_CountsWhatStands(int every, int sooner, int plus, double perSecond)
    {
        var rest = $"\"lifeBack\": [ {{ \"monster\": 42, \"percent\": 20, \"every\": {every} }} ], " +
                   $"\"bossAids\": [ {{ \"monster\": 43, \"lifeBackSooner\": {sooner}, \"lifeBackPlus\": {plus} }}, {{ \"monster\": 44, \"lifeBackSooner\": {sooner}, \"lifeBackPlus\": {plus} }} ], " +
                   "\"boss\": { \"bands\": [ { \"belowPercent\": 50, \"lifeBackPlus\": 4 } ] }";
        var phase = DungeonFile.Parse("cave.json", File(Held("\"oneOf\": [43, 44], \"count\": 2", rest))).PhaseList[0];

        var rate = DungeonManager.BossLifeBackPerSecond(phase);

        rate.Should().BeApproximately(perSecond, 0.001);
    }

    [Fact]
    public void LifeComesBackByEachLinesClock_AndWhatStandsChangesTheBoss()
    {
        Monsters(42, 43);
        var (run, copy) = Make(File(Held(Two, "\"lifeBack\": [ { \"monster\": 42, \"percent\": 10, \"every\": 20 }, { \"monster\": 43, \"percent\": 5, \"every\": 3 } ], " +
                                           "\"bossAids\": [ { \"monster\": 43, \"lifeBackSooner\": 5, \"lifeBackPlus\": 2 } ]")));
        Player(copy);
        Step(run);
        var boss = Of(run, 42).Single();
        var stone = Of(run, 43)[0];
        (boss.Health, stone.Health) = (500, 500);

        Seconds(run, 2);
        (boss.Health, stone.Health).Should().Be((500L, 500L));
        Seconds(run, 2);
        stone.Health.Should().Be(550, "its own line, every 3 s");

        Seconds(run, 7); // 11 s: with two standing every 10 s instead of 20, and 14 % instead of 10
        boss.Health.Should().Be(640);

        foreach (var one in Of(run, 43)) one.Die();
        Seconds(run, 15); // 26 s: 16 since the last, and every 20 again
        boss.Health.Should().Be(640);
        Seconds(run, 6);
        boss.Health.Should().Be(740);

        var allocated = long.MaxValue;
        _tick.Tick(100, ctx => AllocationProbe.Bytes(() =>
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < 1000; i++) run.GiveLinesLifeBack(ctx);
            allocated = Math.Min(allocated, GC.GetAllocatedBytesForCurrentThread() - before);
        }));
        allocated.Should().Be(0);
    }

    [Fact]
    public void TheFewerStand_TheStrongerHeIs()
    {
        Monsters(42, 43);
        var (run, copy) = Make(File(Held(Two, "\"bossAids\": [ { \"monster\": 43, \"strengthOf\": 6 } ]")));
        Player(copy);
        Step(run);

        (run.Taken(100), run.Dealt(100)).Should().Be((200, 200));
        Of(run, 43)[0].Die();
        (run.Taken(100), run.Dealt(100)).Should().Be((300, 300));
        Of(run, 43)[0].Die();
        (run.Taken(100), run.Dealt(100)).Should().Be((600, 600));
    }

    [Fact]
    public void AStoneIsDrawnAtEachReturn()
    {
        Monsters(42, 43, 44);
        var top = false;
        var (run, copy) = Make(File(Held("\"oneOf\": [43, 44], \"backAfterSeconds\": 1", "\"restSeconds\": 0")), dice: new FixedRandom((min, max) => top ? max - 1 : min));
        Player(copy);
        Step(run);
        (Of(run, 43).Count, Of(run, 44).Count).Should().Be((1, 0));

        top = true;
        Of(run, 43)[0].Die();
        Seconds(run, 3);

        (Of(run, 43).Count, Of(run, 44).Count).Should().Be((0, 1));
    }
}
