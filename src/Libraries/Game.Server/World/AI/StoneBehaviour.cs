using System.Collections.Immutable;
using System.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Pallasite.API;
using Pallasite.API.Core.Timekeeping;
using Pallasite.API.Game.World;
using Pallasite.API.Game.World.AI;
using Pallasite.Core.Utils;
using Pallasite.Game.Services;
using Pallasite.Game.World.Entities;

#pragma warning disable CA5394 // the DI's Random: SecureRandom (crypto) in production, a fixed one in tests (S1-81)

namespace Pallasite.Game.World.AI;

public class StoneBehaviour : IBehaviour
{
    private readonly IWorld _world;
    private IEntity? _entity;
    private readonly IMonsterManager _monsterManager;
    private readonly IDropProvider _dropProvider;
    private readonly IAnimationManager _animationManager;
    private readonly ILogger<StoneBehaviour> _logger;
    private readonly IServiceProvider _serviceProvider;
    private readonly Random _random;
    private ImmutableArray<SpawnGroup> _groups;
    private byte _healthChunkCount = 10;
    private long _lastChunk;
    private readonly List<IEntity> _spawnedEntities = new();

    public StoneBehaviour(IWorld world, IMonsterManager monsterManager, IDropProvider dropProvider,
        IAnimationManager animationManager, ILogger<StoneBehaviour> logger,
        IServiceProvider serviceProvider)
    {
        _world = world;
        _monsterManager = monsterManager;
        _dropProvider = dropProvider;
        _animationManager = animationManager;
        _logger = logger;
        _serviceProvider = serviceProvider;
        _random = serviceProvider.GetService<Random>() ?? SecureRandom.Instance;
    }

    public void Init(IEntity entity)
    {
        if (entity is not MonsterEntity mob)
        {
            Debug.Assert(entity is MonsterEntity, "Stone behaviours can only be applied to monster entities");
            return;
        }

        _entity = entity;

        _groups =
        [
            .. GroupIds(mob.Proto.AttackSpeed, mob.Proto.MoveSpeed)
                .Select(x => _world.GetGroup(x))
                .Where(x => x is not null)
                .Cast<SpawnGroup>()
        ];
        if (_groups.IsEmpty)
        {
            _logger.LogWarning("Stone has no groups. You are probably missing the group.txt or group_group.txt");
        }

        _lastChunk = _healthChunkCount;
    }

    /// <summary>The groups a metin calls: the two speed fields are a range of group ids, both ends included, in either order</summary>
    internal static IEnumerable<uint> GroupIds(int first, int second)
    {
        var (from, to) = (Math.Max(0, Math.Min(first, second)), Math.Max(first, second));
        return Enumerable.Range(from, Math.Max(0, to - from + 1)).Select(x => (uint)x);
    }

    public void Update(TickContext ctx)
    {
    }

    public void TookDamage(IEntity? attacker, uint damage)
    {
        if (_entity is null)
        {
            throw new InvalidOperationException("Please call Init first");
        }

        // a tenth of the life the stone really has now (a dungeon grows it after it is made), in whole numbers and never below 1
        var tenth = Math.Max(1, ((MonsterEntity)_entity).MaxHealth / _healthChunkCount);
        var chunk = _entity.Health / tenth;
        if (chunk < _lastChunk && _entity.Health > 0)
        {
            _lastChunk = chunk;
            SpawnMonsters(attacker, _healthChunkCount - (int)chunk);
        }

        if (_entity.Health <= 0)
        {
            foreach (var spawnedEntity in _spawnedEntities)
            {
                if (spawnedEntity.Health > 0)
                {
                    spawnedEntity.Die();
                }
            }

            _spawnedEntities.Clear();
        }
    }

    /// <summary>How many times the group spawns at each tenth of health lost (the first to the tenth)</summary>
    private static readonly int[] SpawnsPerStage = [1, 1, 2, 2, 2, 2, 3, 3, 3, 3];

    /// <summary>One group is drawn for the stage, and it spawns this many times</summary>
    internal static int SpawnsForStage(int stage) => SpawnsPerStage[Math.Clamp(stage, 1, SpawnsPerStage.Length) - 1];

    private void SpawnMonsters(IEntity? attacker, int stage)
    {
        if (_entity is null)
        {
            throw new InvalidOperationException("Please call Init first");
        }

        if (_groups.IsEmpty) return;

        var chosen = _groups[_random.Next(0, _groups.Length)];
        if (_entity.Map is Map { Rules: { } rules } copy)
        {
            // in a copy the call is a boss's call: on free ground, and not past the limit of monsters the copy allows
            for (var n = SpawnsForStage(stage); n > 0 && rules.MayCall(chosen.Members.Length + 1); n--)
            {
                foreach (var monster in copy.SpawnGroupMonsters(chosen.Id, (_entity.PositionX - (int)copy.Position.X) / 100, (_entity.PositionY - (int)copy.Position.Y) / 100))
                {
                    rules.Called(monster);
                    monster.Called = true;
                    _spawnedEntities.Add(monster);
                    if (monster.Behaviour is SimpleBehaviour simple) simple.Target = attacker;
                }
            }

            return;
        }

        for (var n = SpawnsForStage(stage); n > 0; n--)
        {
            var group = chosen;
            foreach (var member in group.Members.Select(x => x.Id).Prepend(group.Leader))
            {
                var x = _entity.PositionX + _random.Next(-1500, 1501);
                var y = _entity.PositionY + _random.Next(-1500, 1501);

                // Create entity instance
                var monster = new MonsterEntity(_monsterManager, _dropProvider, _animationManager, _serviceProvider,
                    _entity.Map!, _logger,
                    member, x, y);
                _world.SpawnEntity(monster);
                _spawnedEntities.Add(monster);
                monster.Called = true;
                monster.CalledBy = _entity as MonsterEntity;
                if (monster.Behaviour is SimpleBehaviour simple)
                {
                    simple.Target = attacker;
                }
            }
        }
    }

    public void OnNewNearbyEntity(IEntity entity)
    {
    }
}
