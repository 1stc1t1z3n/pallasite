using AwesomeAssertions;
using Pallasite.API.Game.Types.Combat;
using Pallasite.API.Game.Types.Entities;
using Pallasite.Game.World.AI;
using Pallasite.Game.World.Entities;
using Pallasite.Tests;

namespace Game.Tests;

/// <summary>The helpers called by the summon number (docs/design/monster-helpers.md)</summary>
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
