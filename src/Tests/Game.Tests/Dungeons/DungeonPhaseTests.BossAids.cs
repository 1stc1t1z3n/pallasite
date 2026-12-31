using AwesomeAssertions;
using Pallasite.Game;
using Pallasite.API.Game.Types.Monsters;
using Pallasite.Game.Dungeons;
using Pallasite.Game.World;
using NSubstitute;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Combat;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.World;
using Pallasite.Tests;

namespace Game.Tests;

/// <summary>What is taken at the entry and the boss that others hold up (docs/design/dungeons/dungeon-pieces.md, P13 to P15)</summary>
public sealed partial class DungeonPhaseTests
{
    private static string Aided(string aids, string until = "{ \"killed\": 42 }") =>
        $"\"timeLimitSeconds\": 600, \"phases\": [ {{ \"at\": {{ \"x\": 500, \"y\": 500 }}, \"spawn\": [ {{ \"monster\": 42, \"x\": 520, \"y\": 520 }}, {{ \"monster\": 43, \"x\": 522, \"y\": 520, \"count\": 2 }} ], \"bossAids\": [ {aids} ], \"until\": {until} }} ]";

    [Fact]
    public void AWrongBossAidOrEntryField_IsRefused()
    {
        static string Entry(string field) => File("\"timeLimitSeconds\": 600").Replace("\"minLevel\"", field + ", \"minLevel\"");

        ((Action)(() => DungeonFile.Parse("cave.json", File(Aided("{ \"monster\": 43, \"shields\": true }"))))).Should().NotThrow();
        foreach (var (file, why) in new[]
                 {
                     (File(Aided("{ \"monster\": 43, \"shields\": true }", "{ \"killed\": \"all\" }")), "for the boss"),
                     (File(Aided("{ \"monster\": 42, \"shields\": true }")), "not the boss"),
                     (File(Aided("{ \"monster\": 44, \"shields\": true }")), "a line of spawn puts"),
                     (File(Aided("{ \"monster\": 43 }")), "does nothing"),
                     (File(Aided("{ \"monster\": 43, \"shields\": true, \"fallen\": true }")), "stand"),
                     (File(Aided("{ \"monster\": 43, \"lifeBackPercent\": 21 }")), "0 to 20"),
                     (File(Aided("{ \"monster\": 43, \"defencePercent\": 91 }")), "-100 to 90"),
                     (File(Aided("{ \"monster\": 43, \"damagePercent\": 201 }")), "-50 to 200"),
                     (Entry("\"takes\": { \"item\": 0 }"), "vnum of the item"),
                     (Entry("\"takes\": { \"item\": 1, \"count\": 201 }"), "1 to 200"),
                     (Entry("\"takes\": { \"item\": 1, \"from\": \"one\" }"), "each or leader"),
                     (Entry("\"everyHours\": 169"), "1 to 168"),
                     (Entry("\"waitMinutes\": 0"), "1 to 1440"),
                     (Entry("\"waitMinutes\": 1441"), "1 to 1440"),
                     (Entry("\"waitMinutes\": 30, \"everyHours\": 1"), "not for a dungeon with everyHours"),
                     (Entry("\"waitMinutes\": 30, \"everyHoursFor\": \"leader\""), "needs entry.everyHours"),
                 })
        {
            var act = () => DungeonFile.Parse("cave.json", file);
            act.Should().Throw<FatalLoadException>(why).Which.Message.Should().Contain(why);
        }
    }

    /// <summary>Asked at each blow, on the tick: the walk over the monsters of the copy allocates nothing</summary>
    [Fact]
    public void AskingTheBossAidsAllocatesNothing()
    {
        _tick.Get<IMonsterManager>().GetMonster(43).Returns(new MonsterData { Id = 43, Name = "stone", TranslatedName = "Stone", Hp = 1, Enchantments = new byte[6], Resists = new byte[11] });
        var (run, copy) = Make(File(Aided("{ \"monster\": 43, \"shields\": true }, { \"monster\": 43, \"fallen\": true, \"defencePercent\": 20, \"damagePercent\": 20 }")));
        Player(copy);
        Step(run);
        var allocated = long.MaxValue;
        AllocationProbe.Bytes(() =>
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < 1000; i++) _ = (run.Shielded(), run.Taken(10), run.Dealt(10));
            allocated = Math.Min(allocated, GC.GetAllocatedBytesForCurrentThread() - before);
        });

        run.Shielded().Should().BeTrue();
        allocated.Should().Be(0);
    }

    /// <summary>A fire whose giver is gone is a blow like any: the shield of a boss holds against it, and it counts at a threshold</summary>
    [Fact]
    public void AFireWithNobodyBehindIt_DoesNotPassTheShieldOfABoss()
    {
        _tick.Get<IMonsterManager>().GetMonster(43).Returns(new MonsterData { Id = 43, Name = "stone", TranslatedName = "Stone", Hp = 1, Enchantments = new byte[6], Resists = new byte[11] });
        var (run, copy) = Make(File(Aided("{ \"monster\": 43, \"shields\": true }")));
        var player = Player(copy);
        Step(run);
        Step(run);
        var boss = run.AliveMonsters.Single(m => m.Proto.Id == 42);
        var health = boss.Health;
        copy.DespawnEntity(player);
        _tick.Tick(10);
        player.Map.Should().BeNull("the giver is gone");
        boss.StartDamageOverTime(EDamageType.FIRE, player, 100, 3, TimeSpan.FromSeconds(1)).Should().BeTrue();

        for (var i = 0; i < 5; i++) boss.UpdateStatus(_tick.NextContext(1000));

        boss.Health.Should().Be(health);
    }
}
