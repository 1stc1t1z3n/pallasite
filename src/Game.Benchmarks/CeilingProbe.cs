using System.Diagnostics;
using System.Globalization;
using NSubstitute;
using Pallasite.API.Game.Types.Monsters;
using Pallasite.API.Game.World;
using Pallasite.Game.Services;
using Pallasite.Tests;

namespace Game.Benchmarks;

/// <summary>
/// `ceiling [ticks] [places]`: the classic respawn at its ceiling of leaderless groups. A full map (1,000 places of a group of 4, so 4,000
/// monsters) runs one simulated hour in which only the leaders are killed, so that every place stands at its ceiling; the same map at its
/// normal count, after the same hour with nobody killed, is the comparison. Both then run 10,000 ticks of 10 ms (the default tick rate),
/// one after the other with no pacing. Run it in Release on a quiet machine.
/// </summary>
internal static class CeilingProbe
{
    private const uint Group = 7; // a leader and three members
    private const int TickMs = 10, RespawnSeconds = 60;
    private const double P99BoundUs = TickMs * 1000 / 2d, PerMonsterBound = 0.05;

    public static int Run(string[] args)
    {
        var ticks = args.Length > 0 ? int.Parse(args[0], CultureInfo.InvariantCulture) : 10_000;
        var places = args.Length > 1 ? int.Parse(args[1], CultureInfo.InvariantCulture) : 1_000;
        var normal = Measure("normal", places, ticks, killLeaders: false);
        var ceiling = Measure("ceiling", places, ticks, killLeaders: true);
        var worse = ceiling.NsPerMonster / normal.NsPerMonster - 1;
        Console.WriteLine($"CEILING per monster: {normal.NsPerMonster:F1} -> {ceiling.NsPerMonster:F1} ns ({worse:+0.0%;-0.0%}), bound +{PerMonsterBound:0%}: {Verdict(worse <= PerMonsterBound)}");
        Console.WriteLine($"CEILING allocation a tick: {normal.Allocated / (double)ticks:F1} -> {ceiling.Allocated / (double)ticks:F1} B, no more than the normal map: {Verdict(ceiling.Allocated <= normal.Allocated)}");
        // 10 of the largest groups of the place (4) without a leader; three followers a group, so the last one takes it to 42
        var reached = ceiling.Monsters == places * 42 && normal.Monsters == places * 4;
        Console.WriteLine($"CEILING reached: {(reached ? "yes" : "NO")} ({ceiling.Monsters / (double)places:F1} monsters a place)");
        return reached ? 0 : 1;
    }

    private static string Verdict(bool ok) => ok ? "PASS" : "FAIL";

    private static (int Monsters, double NsPerMonster, long Allocated) Measure(string name, int places, int ticks, bool killLeaders)
    {
        var groups = Substitute.For<ISpawnGroupProvider>();
        groups.GetSpawnGroupsAsync().Returns(Task.FromResult<IEnumerable<SpawnGroup>>(
            [new SpawnGroup { Id = Group, Leader = 42, Members = [new SpawnMember { Id = 42 }, new SpawnMember { Id = 42 }, new SpawnMember { Id = 42 }] }]));
        groups.GetSpawnGroupCollectionsAsync().Returns(Task.FromResult<IEnumerable<SpawnGroupCollection>>([]));
        using var world = new TickWorld(places, players: 10, spreadMobs: true, groups: groups, spawnGroup: Group, respawnTime: RespawnSeconds,
            dice: new Random(7), settings: new Dictionary<string, string?> { ["Game:Respawn:Classic"] = "true" });
        // the world's first order walks everybody to one corner of the map: here they stay where they spawned
        foreach (var monster in world.Monsters) monster.Stop();
        foreach (var player in world.Players) player.Stop();
        var points = world.Monsters.Select(m => m.Group!.SpawnPoint!).Distinct().ToArray();

        void KillTheLeaders()
        {
            if (!killLeaders) return;
            foreach (var point in points)
                if (point.CurrentGroup is { LeaderGone: false, Leader: { Dead: false } leader }) leader.Die();
        }

        // one hour, in the longest ticks that count whole (500 ms)
        for (var i = 0; i < 7200; i++)
        {
            KillTheLeaders();
            world.ServerTick(500);
        }

        for (var i = 0; i < 500; i++) world.ServerTick(TickMs);
        GC.Collect();

        var monsters = world.Monsters.Count;
        var times = new double[ticks];
        long allocated = 0;
        for (var i = 0; i < ticks; i++)
        {
            KillTheLeaders();
            var bytes = GC.GetAllocatedBytesForCurrentThread();
            var start = Stopwatch.GetTimestamp();
            world.ServerTick(TickMs);
            times[i] = Stopwatch.GetElapsedTime(start).TotalMicroseconds;
            allocated += GC.GetAllocatedBytesForCurrentThread() - bytes;
        }

        var mean = times.Average();
        Array.Sort(times);
        var p99 = times[(int)(ticks * 0.99)];
        var perMonster = mean * 1000 / monsters;
        Console.WriteLine($"CEILING {name,-7}: {monsters} monsters, tick us: mean {mean:F0} p50 {times[ticks / 2]:F0} p99 {p99:F0} max {times[^1]:F0}; " +
                          $"p99 bound {P99BoundUs:F0}: {Verdict(p99 <= P99BoundUs)}; {perMonster:F1} ns a monster; {allocated / (double)ticks:F0} B a tick; {world.LoggedErrors} errors logged");
        return (monsters, perMonster, allocated);
    }
}
