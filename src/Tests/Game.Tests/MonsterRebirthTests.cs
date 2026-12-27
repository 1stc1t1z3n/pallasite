using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NSubstitute;
using Pallasite.API;
using Pallasite.Game.Extensions;
using Pallasite.Game.Services;
using Pallasite.Game.World;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Combat;
using Pallasite.API.Game.Types.Monsters;
using Pallasite.API.Game.World;
using Pallasite.Game.World.Entities;
using Pallasite.Tests;

namespace Game.Tests;

/// <summary>The resurrection number and the reviver companion (docs/design/monster-rebirth.md)</summary>
public class MonsterRebirthTests
{
    private const uint Group = 7, Other = 43;

    private sealed class Lowest : Random
    {
        public override int Next(int minValue, int maxValue) => minValue;
    }

    private static ISpawnGroupProvider Groups()
    {
        var provider = Substitute.For<ISpawnGroupProvider>();
        provider.GetSpawnGroupsAsync().Returns(Task.FromResult<IEnumerable<SpawnGroup>>(
            [new SpawnGroup { Id = Group, Leader = 42, Members = [new SpawnMember { Id = 42 }, new SpawnMember { Id = 42 }, new SpawnMember { Id = 42 }] }]));
        provider.GetSpawnGroupCollectionsAsync().Returns(Task.FromResult<IEnumerable<SpawnGroupCollection>>([]));
        return provider;
    }

    private static void Kill(TickWorld world, MonsterEntity monster) => monster.Damage(world.Players[0], EDamageType.NORMAL, 100_000);

    private static void Run(TickWorld world, double seconds)
    {
        for (var t = 0.0; t < seconds; t += 0.5) world.ServerTick(500);
    }

    [Fact]
    public async Task WithAResurrectionNumber_TheOtherStandsAtOnce_AndTheFirstGivesExperienceButNoYangNorItemsAsync()
    {
        var drops = Substitute.For<IDropProvider>();
        using var world = new TickWorld(1, 1, configure: services => services.Replace(ServiceDescriptor.Singleton(drops)));
        await ((ILoadable)world.Get<IExperienceManager>()).LoadAsync(TestContext.Current.CancellationToken);
        var first = world.Monsters[0];
        (first.Proto.ResurrectionId, first.Proto.Experience) = (Other, 100);
        var player = world.Players[0];
        (player.Player.Level, player.Player.Experience) = (10, 0);
        var experience = player.Player.Experience;

        Kill(world, first);
        world.Tick();

        var next = world.Monsters.Should().ContainSingle(m => !m.Dead).Which;
        (next.Proto.Id, next.PositionX, next.PositionY).Should().Be((Other, first.PositionX, first.PositionY));
        next.Group.Should().BeSameAs(first.Group);
        player.Player.Experience.Should().BeGreaterThan(experience);
        drops.ReceivedCalls().Should().BeEmpty("no yang and no items from the first");

        Kill(world, next);
        drops.ReceivedCalls().Should().NotBeEmpty("the second pays as any monster");
    }

    [Theory]
    [InlineData(EAiFlags.REVIVE, 40, true)]
    [InlineData(EAiFlags.REVIVE, 0, false)]
    [InlineData((EAiFlags)0, 40, false)]
    public void ALivingReviver_BringsTheDeadBackOnce_AndTheSecondDeathGivesNothing(EAiFlags flag, byte chance, bool revived)
    {
        using var world = new TickWorld(1, 1, dice: new Lowest(), groups: Groups(), spawnGroup: Group);
        var leader = world.Monsters.Single(m => m.Group!.Leader == m);
        (leader.Proto.AiFlag, leader.Proto.RevivePoint) = (flag, chance); // one row for all of them
        var alive = world.Monsters.Count;
        var player = world.Players[0];

        Kill(world, leader);
        Run(world, 4.5);

        world.Monsters.Count(m => !m.Dead).Should().Be(revived ? alive : alive - 1);
        if (!revived) return;
        var back = world.Monsters.Single(m => !m.Dead && m.Group!.Leader == m);
        back.Vid.Should().NotBe(leader.Vid);
        back.Health.Should().Be(back.MaxHealth);
        var experience = player.Player.Experience;

        Kill(world, back);
        Run(world, 6);

        player.Player.Experience.Should().Be(experience);
        world.Monsters.Count(m => !m.Dead).Should().Be(alive - 1, "once only");
    }
}
