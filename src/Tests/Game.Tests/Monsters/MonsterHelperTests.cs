using AwesomeAssertions;
using NSubstitute;
using Pallasite.API;
using Pallasite.API.Game.Types.Monsters;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.World;
using Pallasite.Game.Services;
using Pallasite.Game.Extensions;
using Pallasite.API.Game.Types.Combat;
using Pallasite.API.Game.Types.Entities;
using Pallasite.Game.World;
using Pallasite.Game.World.AI;
using Pallasite.Game.World.Entities;
using Pallasite.Tests;

namespace Game.Tests;

/// <summary>The helpers called by the summon number (docs/design/monsters/monster-helpers.md)</summary>
public class MonsterHelperTests
{
    private const uint Kind = 43;

    private sealed class Lowest : Random
    {
        public override int Next(int minValue, int maxValue) => minValue;
    }

    private static (TickWorld World, MonsterEntity Caller) Fight(Dictionary<string, string?>? settings = null)
    {
        var world = new TickWorld(1, 1, dice: new Lowest(), settings: settings);
        var caller = world.Monsters[0];
        caller.Proto.SummonId = Kind;
        caller.SettleSpecial();
        world.Players[0].Health = int.MaxValue;
        caller.Health = 1_000_000;
        caller.Damage(world.Players[0], EDamageType.NORMAL, 1);
        return (world, caller);
    }

    private static List<MonsterEntity> Helpers(TickWorld world) => [.. world.Monsters.Where(m => m.Proto.Id == Kind && !m.Dead)];

    private static void Think(TickWorld world, int seconds)
    {
        for (var i = 0; i < seconds * 2; i++) world.ServerTick(500);
    }

    [Fact]
    public void ACallerInAFight_HasUpToThreeHelpers_InItsGroup_Near_AndAfterTheFirstThreeTheyGiveNothing()
    {
        var (world, caller) = Fight(new() { ["Game:Battle:MonsterHelpersPerFight"] = "4" });
        using var _ = world;

        Think(world, 6);

        var helpers = Helpers(world);
        helpers.Should().HaveCount(3);
        helpers.Should().OnlyContain(h => h.Group == caller.Group && !h.NoKill && ((SimpleBehaviour)h.Behaviour!).Target != null);
        helpers.Should().OnlyContain(h => Math.Abs(h.PositionX - caller.PositionX) <= 300 && Math.Abs(h.PositionY - caller.PositionY) <= 300);

        helpers[0].Damage(world.Players[0], EDamageType.NORMAL, 1_000_000);
        Think(world, 6);

        Helpers(world).Should().HaveCount(3, "a dead one is replaced");
        var fourth = Helpers(world).Except(helpers).Single();
        (fourth.NoKill, fourth.NoLoot).Should().Be((true, true));

        Helpers(world)[0].Damage(world.Players[0], EDamageType.NORMAL, 1_000_000);
        Think(world, 6);
        Helpers(world).Should().HaveCount(2, "four calls is the limit of this fight");
    }

    [Fact]
    public void AStunnedCaller_CallsNobody_UntilTheStunEnds()
    {
        var (world, caller) = Fight();
        using var _ = world;

        caller.StartStun(TimeSpan.FromSeconds(3));
        Think(world, 2);
        Helpers(world).Should().BeEmpty();

        Think(world, 3);
        Helpers(world).Should().NotBeEmpty();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AHelper_DoesNotStandAgain_NorCallItsOwn(bool byNumber)
    {
        var (world, caller) = Fight(new() { ["Game:Battle:MonsterHelpersPerFight"] = "1" });
        using var _ = world;
        Think(world, 2);
        var helper = Helpers(world).Single();
        // the row of the helper's kind: it would stand again and call
        (helper.Proto.ResurrectionId, helper.Proto.SummonId) = (byNumber ? caller.Proto.Id : 0, caller.Proto.Id);
        (helper.Proto.AiFlag, helper.Proto.RevivePoint) = (byNumber ? 0 : EAiFlags.REVIVE, 100);
        var before = world.Monsters.Count;

        helper.SettleSpecial();
        Think(world, 4);
        world.Monsters.Count.Should().Be(before, "a helper calls nobody");
        helper.Damage(world.Players[0], EDamageType.NORMAL, 1_000_000);
        Think(world, 4);

        world.Monsters.Where(m => !m.Dead).Should().Equal([caller], "nothing stands up where the helper fell");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ACallerThatStandsUpAgain_LosesItsHelpers_AndGoesOnWithItsCount(bool byNumber)
    {
        // a group of four, so that somebody is left to revive it; the limit of the fight is two
        var world = new TickWorld(1, 1, dice: new Lowest(), groups: Groups(), spawnGroup: 7,
            settings: new Dictionary<string, string?> { ["Game:Battle:MonsterHelpersPerFight"] = "2" });
        using var _ = world;
        var caller = world.Monsters.Single(m => m.Group!.Leader == m);
        var row = caller.Proto; // one row for the four
        row.SummonId = Kind;
        caller.SettleSpecial();
        world.Players[0].Health = int.MaxValue;
        foreach (var mate in world.Monsters.Where(m => m != caller)) mate.StartStun(TimeSpan.FromMinutes(5)); // only the leader calls
        caller.Damage(world.Players[0], EDamageType.NORMAL, 1);
        Think(world, 4);
        Helpers(world).Should().HaveCount(2);
        row.SummonId = 0; // the others call nobody
        (row.ResurrectionId, row.AiFlag, row.RevivePoint) = (byNumber ? row.Id : 0, byNumber ? 0 : EAiFlags.REVIVE, 100);
        var before = world.Monsters.ToList();

        caller.Damage(world.Players[0], EDamageType.NORMAL, 10_000_000);
        Think(world, 5);

        Helpers(world).Should().BeEmpty("they leave with the death");
        var again = world.Monsters.Where(m => !m.Dead).Except(before).Should().ContainSingle().Which;
        row.SummonId = Kind;
        again.SettleSpecial();
        again.Damage(world.Players[0], EDamageType.NORMAL, 1);
        Think(world, 4);
        Helpers(world).Should().BeEmpty("the two of this fight were called");
    }

    private static ISpawnGroupProvider Groups()
    {
        var provider = Substitute.For<ISpawnGroupProvider>();
        provider.GetSpawnGroupsAsync().Returns(Task.FromResult<IEnumerable<SpawnGroup>>(
            [new SpawnGroup { Id = 7, Leader = 42, Members = [new SpawnMember { Id = 42 }, new SpawnMember { Id = 42 }, new SpawnMember { Id = 42 }] }]));
        provider.GetSpawnGroupCollectionsAsync().Returns(Task.FromResult<IEnumerable<SpawnGroupCollection>>([]));
        return provider;
    }

    [Fact]
    public void TheThreeThatPay_AreForEachLifeOfTheCaller_NotForEachFight()
    {
        var (world, caller) = Fight();
        using var _ = world;
        Think(world, 6);
        Helpers(world).Should().HaveCount(3).And.OnlyContain(h => !h.NoKill);

        caller.EndHelperFight(); // what giving up does
        Think(world, 6);

        Helpers(world).Should().HaveCount(3).And.OnlyContain(h => h.NoKill && h.NoLoot);
    }

    [Fact]
    public void ACallerOnAMapThatIsClosing_CallsNobody()
    {
        var (world, caller) = Fight();
        using var _ = world;
        ((Map)caller.Map!).Closing = true;

        Think(world, 6);

        Helpers(world).Should().BeEmpty();
    }

    [Fact]
    public void TheHelpers_LeaveWhenTheCallerDies()
    {
        var (world, caller) = Fight();
        using var _ = world;
        Think(world, 6);
        Helpers(world).Should().NotBeEmpty();

        caller.Damage(world.Players[0], EDamageType.NORMAL, 10_000_000);
        Think(world, 1);

        Helpers(world).Should().BeEmpty();
    }

    private sealed class Counting : ICopyRules
    {
        public HashSet<MonsterEntity> Waited { get; } = [];
        public int ExperiencePercentOf(MonsterEntity monster) => 100;
        public bool NoDrops(MonsterEntity monster) => false;
        public void MonsterDied(MonsterEntity monster) => Waited.Remove(monster);
        public void PlayerDied(PlayerEntity player) { }
        public bool MayComeBack(PlayerEntity player) => true;
        public void Acted() { }
        public bool MayCall(int count) => true;
        public void Called(MonsterEntity monster) => Waited.Add(monster);
        public void Gone(MonsterEntity monster) => Waited.Remove(monster);
    }

    [Fact]
    public void TheRulesOfACopy_AreTold_WhenHelpersLeaveAlive()
    {
        var (world, caller) = Fight();
        using var _ = world;
        var rules = new Counting();
        ((Map)caller.Map!).Rules = rules;
        Think(world, 6);
        rules.Waited.Should().NotBeEmpty();

        world.Players[0].Health = 0;
        world.Players[0].Die();
        Think(world, 2);

        rules.Waited.Should().BeEmpty();
    }

    [Fact]
    public void TheHelpers_LeaveWhenTheCallerGivesUp()
    {
        var (world, _) = Fight();
        using var __ = world;
        Think(world, 6);
        Helpers(world).Should().NotBeEmpty();

        world.Players[0].Health = 0; // the target is lost
        world.Players[0].Die();
        Think(world, 2);

        Helpers(world).Should().BeEmpty();
    }
}
