using BenchmarkDotNet.Attributes;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Players;
using Pallasite.API.Packets;
using Pallasite.Game.PacketHandlers.Game;
using Pallasite.Game.Services;
using Pallasite.Game.World.Entities;
using Pallasite.Tests;

namespace Game.Benchmarks.Benchmarks;

/// <summary>
/// A player walking among 200 monsters, with <see cref="_portals"/> portals in view: the move packet and the tick that follows it
/// (Map.Update looks again at who is near, and at the portals of the map)
/// </summary>
[MemoryDiagnoser]
#pragma warning disable CA1063 // implement IDisposable correctly - not requried here
public class WalkAmongMonstersBenchmark : IDisposable
{
    private const uint PortalId = 9001;

    [Params(0, 10)] public int _portals;

    private TickWorld _world = null!;
    private CharacterMoveHandler _handler = null!;
    private IGameConnection _mover = null!;
    private CharacterMove _move = null!;
    private int _step;

    [GlobalSetup]
    public void GlobalSetup()
    {
        _world = new TickWorld(mobs: 200, players: 1);
        _handler = new CharacterMoveHandler(NullLogger<CharacterMoveHandler>.Instance);
        _mover = _world.Connections[0];
        _move = new CharacterMove { MovementType = CharacterMovementType.MOVE };

        _world.Get<IMonsterManager>().GetMonster(PortalId).Returns(new MonsterData
        {
            Id = PortalId, Name = "gate 100 100", Type = EEntityType.GOTO, Hp = 1, DamageRange = [1, 1], Enchantments = new byte[6],
            Resists = new byte[11]
        });
        var map = _world.World.GetMapAt(0, 0)!;
        for (var i = 0; i < _portals; i++)
        {
            // in view, and too far to take him
            _world.World.SpawnEntity(new MonsterEntity(_world.Get<IMonsterManager>(), _world.Get<IDropProvider>(), _world.Get<IAnimationManager>(),
                _world.Get<IServiceProvider>(), map, NullLogger.Instance, PortalId, 52_000 + i * 300, 50_000));
        }

        _world.Tick();
        if (map.Entities.Count != 201 + _portals) throw new InvalidOperationException("The portals are not on the map");
    }

    [Benchmark]
    public void Walk()
    {
        _step ^= 1;
        _move.PositionX = 50_000 + _step * 10;
        _move.PositionY = 50_000;
#pragma warning disable VSTHRD002, VSTHRD110 // the handler completes synchronously
        _handler.ExecuteAsync(new GamePacketContext<CharacterMove>(_move, _mover));
#pragma warning restore VSTHRD002, VSTHRD110
        _world.Tick(100);
    }

    public void Dispose() => _world.Dispose();
}
