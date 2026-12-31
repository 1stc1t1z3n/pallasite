using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Pallasite.API;
using Pallasite.API.Game.Types.Combat;
using Pallasite.API.Game.World;
using Pallasite.API.Game.World.AI;
using Pallasite.Game.Services;
using Pallasite.Game.World.Entities;
using Pallasite.Tests;
using Xunit;

namespace Game.Tests;

/// <summary>A metin made inside a staff command (/m) is given the command's scope, which is closed when the command ends: it must still call its monsters</summary>
public sealed class StoneScopeTests
{
    private static ISpawnGroupProvider Groups()
    {
        var provider = Substitute.For<ISpawnGroupProvider>();
        provider.GetSpawnGroupsAsync().Returns(Task.FromResult<IEnumerable<SpawnGroup>>(
            [new SpawnGroup { Id = 7, Leader = 42, Members = [new SpawnMember { Id = 42 }] }]));
        provider.GetSpawnGroupCollectionsAsync().Returns(Task.FromResult<IEnumerable<SpawnGroupCollection>>([]));
        return provider;
    }

    private static async Task<int> CallsAsync(bool fromAClosedScope)
    {
        using var world = new TickWorld(0, 1, groups: Groups());
        await world.Get<IWorld>().LoadAsync();
        var player = world.Players[0];
        var map = player.Map!;
        var scope = world.Get<IServiceScopeFactory>().CreateScope();
        var provider = fromAClosedScope ? scope.ServiceProvider : world.Get<IServiceProvider>();
        var stone = new MonsterEntity(world.Get<IMonsterManager>(), world.Get<IDropProvider>(), world.Get<IAnimationManager>(), provider,
            map, NullLogger.Instance, 44, player.PositionX, player.PositionY);
        world.Get<IWorld>().SpawnEntity(stone);
        world.Tick(); // the stone enters the map and is set up
        scope.Dispose(); // the command is over
        var before = map.Entities.OfType<MonsterEntity>().Count();

        stone.Damage(player, EDamageType.NORMAL, (int)(stone.Proto.Hp / 5));

        world.Tick(); // the called monsters enter the map
        return map.Entities.OfType<MonsterEntity>().Count() - before;
    }

    [Fact]
    public async Task AStoneMadeInACommand_StillCallsItsMonsters_AfterTheCommandsScopeIsClosedAsync() =>
        (await CallsAsync(fromAClosedScope: true)).Should().BePositive();

    [Fact]
    public async Task AStoneOfTheMap_CallsItsMonstersAsync() =>
        (await CallsAsync(fromAClosedScope: false)).Should().BePositive();
}
