using System.Reflection;
using BenchmarkDotNet.Attributes;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Packets;
using Pallasite.Game;
using Pallasite.Game.World.Entities;
using Pallasite.Tests;

namespace Game.Benchmarks.Benchmarks;

/// <summary>
/// A tick of a fight between players, with the PvP modes off and on, each hit through the player's queue as the tick runs them; the check
/// of a hit is inside the whole of it: the damage, the DamageInfo and the broadcast to the six players in view.
/// <see cref="Pvp_Fight_Tick"/>: one hit between two kingdoms and one in a duel inside a kingdom. Both land in every build, so builds
/// and modes compare the same work.
/// <see cref="Pvp_Free_Tick"/>: the hit of a player in the free mode on another of his kingdom, which lands only where the modes exist
/// and are on (elsewhere it is the refused hit of one kingdom). Its own number, not one to compare across builds.
/// </summary>
[MemoryDiagnoser]
#pragma warning disable CA1063 // implement IDisposable correctly - not requried here
public class PvpFightBenchmark : IDisposable
{
    [Params(false, true)] public bool Modes;

    private TickWorld _world = null!;
    private PlayerEntity[] _attackers = null!;
    private PlayerEntity[] _victims = null!;
    private PlayerInbox.Item[] _hits = null!;

    [GlobalSetup]
    public void GlobalSetup()
    {
        _world = new TickWorld(0, players: 6, unpacedAttacks: true, firstPlayerId: 1,
            settings: new Dictionary<string, string?> { ["Game:Pvp:Modes"] = Modes ? "true" : "false" });
        var players = _world.Players;
        foreach (var player in players)
        {
            player.Empire = player.Player.Empire = EEmpire.SHINSOO;
            player.SetPoint(EPoint.LEVEL, 50);
        }

        players[1].Empire = players[1].Player.Empire = EEmpire.JINNO; // 0 hits 1: two kingdoms

        var pvp = _world.Get<PvpManager>();
        pvp.Request(players[2], players[3]); // 2 hits 3: a duel
        pvp.Request(players[3], players[2]);

        // 4 hits 5 in the free mode. Asked by name: a build without the modes has no such method, and its 4 is then peaceful
        var choose = typeof(PlayerEntity).GetMethod("ChoosePvpMode", BindingFlags.Instance | BindingFlags.NonPublic);
        var free = choose is not null && Modes;
        if (free) choose!.Invoke(players[4], [2]);

        _attackers = [players[0], players[2]];
        _victims = [players[1], players[3]];
        _hits = [.. _victims.Select(v => new PlayerInbox.Item(new Attack { Vid = v.Vid }, 0, 0))];
        _free = [players[4], players[5]]; // the world owns them
        _freeHit = new PlayerInbox.Item(new Attack { Vid = _free[1].Vid }, 0, 0);

        // what is measured is what this says: both hits land, the free one only in the free mode
        Pvp_Fight_Tick();
        Pvp_Free_Tick();
        for (var i = 0; i < _victims.Length; i++)
        {
            if (_victims[i].Health >= Life) throw new InvalidOperationException($"Hit {i} did not land");
        }

        if (_free[1].Health < Life != free) throw new InvalidOperationException($"The free hit landed: {!free}, expected the other");
    }

    private const long Life = 1_000_000_000;
    private PlayerEntity[] _free = null!; // the one in the free mode and his victim
    private PlayerInbox.Item _freeHit;

    [Benchmark]
    public void Pvp_Fight_Tick()
    {
        for (var i = 0; i < _hits.Length; i++)
        {
            _victims[i].Health = Life; // nobody dies, whatever the count of runs
            _attackers[i].QueueForTheTick(_hits[i]);
        }

        _world.Tick(0);
    }

    [Benchmark]
    public void Pvp_Free_Tick()
    {
        _free[1].Health = Life;
        _free[0].QueueForTheTick(_freeHit);
        _world.Tick(0);
    }

    public void Dispose() => _world.Dispose();
}
