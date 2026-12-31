using System.Collections.Immutable;
using Microsoft.Extensions.Logging;
using Pallasite.Game;
using Pallasite.Game.World;
using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NSubstitute;
using Pallasite.API;
using Pallasite.Game.Extensions;
using Pallasite.Game.Services;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Combat;
using Pallasite.API.Game.Types.Monsters;
using Pallasite.API.Game.World;
using Pallasite.Game.World.Entities;
using Pallasite.Tests;

namespace Game.Tests;

/// <summary>The resurrection number and the reviver companion (docs/design/monsters/monster-rebirth.md)</summary>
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

    private sealed class Rules : ICopyRules
    {
        public int PhasesOver { get; set; }
        public int ExperiencePercentOf(MonsterEntity monster) => 100;
        public bool NoDrops(MonsterEntity monster) => false;
        public void MonsterDied(MonsterEntity monster) { }
        public void PlayerDied(PlayerEntity player) { }
        public bool MayComeBack(PlayerEntity player) => true;
        public void Acted() { }
        public bool MayCall(int count) => true;
        public void Called(MonsterEntity monster) { }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void NobodyIsRevived_OnAMapThatCloses_NorOnceThePhaseIsOver(bool closing, bool phaseOver)
    {
        using var world = new TickWorld(1, 1, dice: new Lowest(), groups: Groups(), spawnGroup: Group);
        var leader = world.Monsters.Single(m => m.Group!.Leader == m);
        (leader.Proto.AiFlag, leader.Proto.RevivePoint) = (EAiFlags.REVIVE, 100);
        var map = (Map)leader.Map!;
        var rules = new Rules();
        map.Rules = rules;
        var alive = world.Monsters.Count;

        Kill(world, leader);
        map.Closing = closing;
        if (phaseOver) rules.PhasesOver++;
        Run(world, 4.5);

        world.Monsters.Count(m => !m.Dead).Should().Be(closing || phaseOver ? alive - 1 : alive);
    }

    [Fact]
    public void AResurrectionNumberThatIsUnknown_ItsOwnOrInALoop_IsDroppedAtTheLoad()
    {
        static MonsterData Monster(uint id, uint next) => new() { Id = id, ResurrectionId = next };
        ImmutableArray<MonsterData> monsters =
        [
            Monster(1, 2), Monster(2, 0), // a chain that ends: kept
            Monster(3, 99), // unknown
            Monster(4, 4), // its own
            Monster(5, 6), Monster(6, 7), Monster(7, 5), // a loop
            Monster(8, 5) // leads into the loop, which is no longer one once it is dropped
        ];
        var logger = new Listed();

        MonsterManager.DropBrokenResurrections(logger, monsters);

        monsters.Select(m => m.ResurrectionId).Should().Equal(2u, 0u, 0u, 0u, 0u, 0u, 0u, 5u);
        logger.Lines.Should().HaveCount(5);
    }

    private sealed class Listed : ILogger
    {
        public List<string> Lines { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Lines.Add(formatter(state, exception));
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

    [Fact]
    public void WhatStandsInThePlaceOfOneAStoneCalled_KeepsTheMarksOfTheCall()
    {
        using var world = new TickWorld(1, 1);
        var first = world.Monsters[0];
        first.Proto.ResurrectionId = Other;
        var stone = ((Map)first.Map!).SpawnMonster(44, (first.PositionX - (int)first.Map!.Position.X) / 100, (first.PositionY - (int)first.Map!.Position.Y) / 100)!;
        world.Tick();
        (first.Called, first.CalledBy) = (true, stone);

        Kill(world, first);
        world.Tick();

        var next = world.Monsters.Single(m => !m.Dead && m != stone);
        (next.Called, next.CalledBy).Should().Be((true, stone));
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

    [Fact]
    public void OneKilledByAFireWithNobodyBehindIt_StillStandsAgain()
    {
        using var world = new TickWorld(2, 1, dice: new Lowest());
        var (monster, burner) = (world.Monsters[0], world.Monsters[1]);
        monster.Proto.ResurrectionId = 42;
        var map = (Map)monster.Map!;
        monster.Health = 5;
        map.DespawnEntity(burner);
        world.Tick(10);
        burner.Map.Should().BeNull("the giver is gone");
        monster.StartDamageOverTime(EDamageType.FIRE, burner, 100, 1, TimeSpan.FromSeconds(1)).Should().BeTrue();

        Run(world, 1);

        monster.Dead.Should().BeTrue();
        map.Entities.OfType<MonsterEntity>().Should().ContainSingle(m => !m.Dead, "it stands again");
    }
}
