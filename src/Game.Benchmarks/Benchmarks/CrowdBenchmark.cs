using BenchmarkDotNet.Attributes;
using Microsoft.Extensions.Logging.Abstractions;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Players;
using Pallasite.API.Packets;
using Pallasite.Game.PacketHandlers.Game;
using Pallasite.Game.World.Entities;
using Pallasite.Tests;

namespace Game.Benchmarks.Benchmarks;

/// <summary>
/// A crowd in one view: 240 players and 1,800 monsters at one spot (a guild war, a boss, the town), 960 of the monsters
/// fighting. Crowd_Tick: one tick of 10 ms with 6 hits and 5 moves, about 2.5 hits and 2 moves a second for each player;
/// Crowd_Move: one move and the tick after it, where the view of the one who moved is worked out again among 2,040.
/// Crowd_AllWalk: one tick while all 240 walk, each sending a goal 150 units ahead every 300 ms (a client walking),
/// one way then back so the crowd stays in one view.
/// </summary>
[MemoryDiagnoser]
#pragma warning disable CA1063 // implement IDisposable correctly - not requried here
public class CrowdBenchmark : IDisposable
{
    private const int Players = 240;

    private TickWorld _world = null!;
    private CharacterMoveHandler _handler = null!;
    private Attack[] _attacks = null!;
    private CharacterMove[] _moves = null!;
    private int _n;

    [GlobalSetup(Targets = [nameof(Crowd_Tick), nameof(Crowd_Move)])]
    public void GlobalSetup()
    {
        _world = new TickWorld(1800, players: Players, unpacedAttacks: true, mobAttack: new Animation(1.4f, 0, 0, 0));
        foreach (var p in _world.Players) p.Health = int.MaxValue; // nobody dies
        var mobs = _world.Monsters;
        for (var i = 0; i < mobs.Count; i++)
        {
            mobs[i].Health = long.MaxValue / 2;
            if (i / Players % 2 != 0) continue;
            var player = _world.Players[i % Players];
            mobs[i].Move(player.PositionX + 50, player.PositionY); // inside its reach (150)
            mobs[i].Target = player;
        }

        _handler = new CharacterMoveHandler(NullLogger<CharacterMoveHandler>.Instance);
        _attacks = new Attack[Players];
        _moves = new CharacterMove[Players];
        for (var i = 0; i < Players; i++)
        {
            _attacks[i] = new Attack { Vid = mobs[i].Vid }; // the monster that fights player i
            _moves[i] = new CharacterMove { MovementType = CharacterMovementType.MOVE };
        }

        for (var i = 0; i < 1000; i++) _world.Tick(10);
        Console.WriteLine($"// {_world.LoggedErrors} errors logged");
    }

    /// <summary>The same crowd, walking for 3 s before it is measured</summary>
    [GlobalSetup(Target = nameof(Crowd_AllWalk))]
    public void WalkSetup()
    {
        GlobalSetup();
        for (var i = 0; i < 300; i++) Crowd_AllWalk();
        var walking = 0;
        foreach (var p in _world.Players) walking += p.State == EEntityState.MOVING ? 1 : 0;
        Console.WriteLine($"// walking: {walking} of {Players} after 3 s, {_world.LoggedErrors} errors logged");
    }

    [Benchmark]
    public void Crowd_Tick()
    {
        for (var k = 0; k < 6; k++)
        {
            var i = _n++ % Players;
            _world.Players[i].QueueForTheTick(new PlayerInbox.Item(_attacks[i], 0, 0));
        }

        for (var k = 0; k < 5; k++) Move((_n * 7 + k) % Players);
        _world.Tick(10);
    }

    [Benchmark]
    public void Crowd_AllWalk()
    {
        _walkTicks++;
        for (var i = 0; i < Players; i++)
        {
            // a goal every 30 ticks for each, spread over the ticks: 8 goals a tick
            if ((_walkTicks + i) % 30 != 0) continue;
            var player = _world.Players[i];
            var move = _moves[i];
            move.PositionX = player.PositionX + ((_walkTicks + i) / 30 % 2 == 0 ? 150 : -150);
            move.PositionY = player.PositionY;
#pragma warning disable VSTHRD002, VSTHRD110 // the handler completes synchronously
            _handler.ExecuteAsync(new GamePacketContext<CharacterMove>(move, _world.Connections[i]));
#pragma warning restore VSTHRD002, VSTHRD110
        }

        _world.Tick(10);
    }

    private int _walkTicks;

    [Benchmark]
    public void Crowd_Move()
    {
        Move(_n++ % Players);
        _world.Tick(10);
    }

    /// <summary>10 units to one side or the other: well within the run speed, so the validator takes every step</summary>
    private void Move(int i)
    {
        var player = _world.Players[i];
        var move = _moves[i];
        move.PositionX = player.PositionX + ((_n & 1) == 0 ? 10 : -10);
        move.PositionY = player.PositionY;
#pragma warning disable VSTHRD002, VSTHRD110 // the handler completes synchronously
        _handler.ExecuteAsync(new GamePacketContext<CharacterMove>(move, _world.Connections[i]));
#pragma warning restore VSTHRD002, VSTHRD110
    }

    public void Dispose() => _world.Dispose();
}
