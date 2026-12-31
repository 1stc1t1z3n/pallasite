using System.Diagnostics;
using System.Globalization;
using NSubstitute;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Monsters;
using Pallasite.API.Game.World;
using Pallasite.Game.Services;
using Pallasite.Tests;

namespace Game.Benchmarks;

/// <summary>
/// `ceiling [ticks] [places] [groups]` (groups: Game:Respawn:MaxLeaderlessGroups, 10 by default): the classic respawn at its ceiling of leaderless groups. A full map (1,000 places of a group of 4) runs one
/// simulated hour in which only the leaders are killed, so that every place stands at its ceiling of 42 monsters. The comparison is as many
/// monsters in whole places (10,500 of 4), after the same hour with nobody killed. A third run is the ceiling again with 100 players who
/// walk. Each then runs 10,000 ticks of 10 ms (the default tick rate), one after the other with no pacing. Run it in Release on a quiet machine.
/// </summary>
internal static class CeilingProbe
{
    private const uint Group = 7; // a leader and three members
    private const int TickMs = 10, RespawnSeconds = 60, Walkers = 100;
    private const double P99BoundUs = TickMs * 1000 / 2d, PerMonsterBound = 0.05, PacketBytesBound = 0.1;

    private sealed record Result(int Monsters, double NsPerMonster, double P99, double BytesPerTick, double BytesPerPacket);

    public static int Run(string[] args)
    {
        var ticks = args.Length > 0 ? int.Parse(args[0], CultureInfo.InvariantCulture) : 10_000;
        var places = args.Length > 1 ? int.Parse(args[1], CultureInfo.InvariantCulture) : 1_000; // even: the whole places are 10.5 times as many
        var groups = args.Length > 2 ? int.Parse(args[2], CultureInfo.InvariantCulture) : 10;
        var perPlace = (groups * 4 + 2) / 3 * 3; // followers only, three a group, until they number `groups` groups of 4 or more
        var whole = Measure("whole", places * perPlace / 4, ticks, killLeaders: false, walkers: 0, groups);
        var ceiling = Measure("ceiling", places, ticks, killLeaders: true, walkers: 0, groups);
        var walking = Measure("walking", places, ticks, killLeaders: true, walkers: Walkers, groups);
        var worse = ceiling.NsPerMonster / whole.NsPerMonster - 1;
        Console.WriteLine($"CEILING per monster, against whole places: {whole.NsPerMonster:F1} -> {ceiling.NsPerMonster:F1} ns ({worse:+0.0%;-0.0%}), bound +{PerMonsterBound:0%}: {Verdict(worse <= PerMonsterBound)}");
        // What a tick allocates is one movement packet of about 40 bytes for each monster step that somebody sees, shared by all who see it and gone
        // at once: more monsters in view, more bytes. So the bound is for each step seen (the packets one standing player gets; they all stand together)
        Console.WriteLine($"CEILING allocation for each step seen (the movement packet made for it): {whole.BytesPerPacket:F0} -> {ceiling.BytesPerPacket:F0} B " +
                          $"({whole.BytesPerTick:F1} -> {ceiling.BytesPerTick:F1} B a tick), bound +{PacketBytesBound:0%}: {Verdict(ceiling.BytesPerPacket <= whole.BytesPerPacket * (1 + PacketBytesBound))}");
        Console.WriteLine($"CEILING p99 with {Walkers} walking players: {walking.P99:F0} us, bound {P99BoundUs:F0}: {Verdict(walking.P99 <= P99BoundUs)}");
        var reached = whole.Monsters == places * perPlace && ceiling.Monsters == places * perPlace && walking.Monsters == places * perPlace;
        Console.WriteLine($"CEILING reached: {(reached ? "yes" : "NO")} ({ceiling.Monsters / (double)places:F1} monsters a place)");
        return reached ? 0 : 1;
    }

    private static string Verdict(bool ok) => ok ? "PASS" : "FAIL";

    private static Result Measure(string name, int places, int ticks, bool killLeaders, int walkers, int limit)
    {
        var groups = Substitute.For<ISpawnGroupProvider>();
        groups.GetSpawnGroupsAsync().Returns(Task.FromResult<IEnumerable<SpawnGroup>>(
            [new SpawnGroup { Id = Group, Leader = 42, Members = [new SpawnMember { Id = 42 }, new SpawnMember { Id = 42 }, new SpawnMember { Id = 42 }] }]));
        groups.GetSpawnGroupCollectionsAsync().Returns(Task.FromResult<IEnumerable<SpawnGroupCollection>>([]));
        using var world = new TickWorld(places, players: walkers > 0 ? walkers : 10, spreadMobs: true, groups: groups, spawnGroup: Group, respawnTime: RespawnSeconds,
            dice: new Random(7), settings: new Dictionary<string, string?> { ["Game:Respawn:Classic"] = "true", ["Game:Respawn:MaxLeaderlessGroups"] = limit.ToString(CultureInfo.InvariantCulture) });
        // the world's first order walks everybody to one corner of the map: here they stay where they spawned
        foreach (var monster in world.Monsters) monster.Stop();
        foreach (var player in world.Players) player.Stop();
        var points = world.Monsters.Select(m => m.Group!.SpawnPoint!).Distinct().ToArray();

        var killed = 0;
        void KillTheLeaders()
        {
            if (!killLeaders) return;
            foreach (var point in points)
            {
                if (point.CurrentGroup is not { LeaderGone: false, Leader: { Dead: false } leader }) continue;
                leader.Die();
                killed++;
            }
        }

        // one hour, in the longest ticks that count whole (500 ms)
        for (var i = 0; i < 7200; i++)
        {
            KillTheLeaders();
            world.ServerTick(500);
        }

        // the walkers: apart from each other over the ground the monsters stand on, then to and fro, 2 s each way
        var homes = new (int X, int Y)[walkers];
        if (walkers > 0)
        {
            var monstersNow = world.Monsters;
            int left = monstersNow.Min(m => m.PositionX), width = monstersNow.Max(m => m.PositionX) - left;
            int top = monstersNow.Min(m => m.PositionY), height = monstersNow.Max(m => m.PositionY) - top;
            var side = (int)Math.Ceiling(Math.Sqrt(walkers));
            for (var w = 0; w < walkers; w++)
            {
                homes[w] = (left + width * (w % side * 2 + 1) / (side * 2), top + height * (w / side * 2 + 1) / (side * 2));
                world.Players[w].Move(homes[w].X, homes[w].Y);
            }
        }

        var turn = 0;
        void Walk()
        {
            // one in 200 ticks for each, spread over them
            for (var w = turn % 200; w < walkers; w += 200)
                world.Players[w].Goto(homes[w].X + (turn / 200 % 2 == 0 ? 1000 : 0), homes[w].Y, world.Now);
            turn++;
        }

        for (var i = 0; i < 500; i++)
        {
            Walk();
            world.ServerTick(TickMs);
        }

        GC.Collect();
        var killedBefore = killed;
        var sentBefore = world.Connections[0].Sent;

        var monsters = world.Monsters.Count;
        var times = new double[ticks];
        long allocated = 0;
        for (var i = 0; i < ticks; i++)
        {
            KillTheLeaders();
            Walk();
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
        var packets = world.Connections[0].Sent - sentBefore;
        Console.WriteLine($"CEILING {name,-7}: {monsters} monsters, tick us: mean {mean:F0} p50 {times[ticks / 2]:F0} p99 {p99:F0} max {times[^1]:F0}; " +
                          $"p99 bound {P99BoundUs:F0}: {Verdict(p99 <= P99BoundUs)}; {perMonster:F1} ns a monster; {allocated / (double)ticks:F0} B a tick; {killed - killedBefore} leaders killed and {packets} packets to one player in these ticks; " +
                          $"{world.Players.Count(p => p.State == EEntityState.MOVING)} players walking; {world.LoggedErrors} errors logged");
        return new(monsters, perMonster, p99, allocated / (double)ticks, allocated / (double)Math.Max(1, packets));
    }
}
