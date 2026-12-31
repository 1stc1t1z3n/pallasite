using System.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using NSubstitute;
using Pallasite;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Players;
using Pallasite.Game.Dungeons;
using Pallasite.Game.World.Entities;
using Pallasite.Tests;

namespace Game.Benchmarks;

/// <summary>
/// `dungeonprobe [rounds] [seconds] [runs players monsters]`: 20 dungeon runs at once (4 players and 60 monsters each, unless the last three say else), for some seconds of game time, then all of them end; three
/// rounds by default, to see whether the memory comes back. It prints the time of a tick with no run and with the runs, and the managed heap before, during
/// and after each round. A round ends by closing the copies after the players left: no socket, no database.
/// </summary>
internal static class DungeonProbe
{
    private static int Runs = 20, PlayersPerRun = 4, PerRun = 60;

    private const string File = """
        { "id": "probe", "map": "test_map",
          "entry": { "npc": 9000, "minLevel": 1, "maxLevel": 120, "minPlayers": 1, "maxPlayers": 4, "x": 500, "y": 500 },
          "exit": { "map": "test_map", "x": 600, "y": 600 },
          "timeLimitSeconds": 3600,
          "phases": [ { "at": { "x": 500, "y": 500 }, "spawn": [ { "monster": 42, "x": 500, "y": 500, "count": COUNT } ], "until": { "killed": "all" } } ] }
        """;

    public static int Run(string[] args)
    {
        var rounds = args.Length > 0 ? int.Parse(args[0], System.Globalization.CultureInfo.InvariantCulture) : 3;
        var seconds = args.Length > 1 ? int.Parse(args[1], System.Globalization.CultureInfo.InvariantCulture) : 60;
        if (args.Length > 4) (Runs, PlayersPerRun, PerRun) = (int.Parse(args[2], System.Globalization.CultureInfo.InvariantCulture), int.Parse(args[3], System.Globalization.CultureInfo.InvariantCulture), int.Parse(args[4], System.Globalization.CultureInfo.InvariantCulture));
        using var world = new TickWorld(0, 0, settings: new Dictionary<string, string?> { ["Game:Dungeons:MaxCopies"] = "100" });
        var file = DungeonFile.Parse("probe.json", File.Replace("COUNT", PerRun.ToString()).Replace("\"timeLimitSeconds\"", $"\"monstersAtOnce\": {Math.Max(60, PerRun)}, \"timeLimitSeconds\""));
        var id = 1000u;

        Round(world, file, ref id, 5, print: null); // warm: the compiler and the pools
        for (var round = 1; round <= rounds; round++) Round(world, file, ref id, seconds, print: $"round {round}");
        Console.WriteLine($"errors logged: {world.LoggedErrors}");
        foreach (var error in world.FirstErrors) Console.WriteLine(error);
        return world.LoggedErrors == 0 ? 0 : 1;
    }

    private static void Round(TickWorld world, DungeonFile file, ref uint id, int seconds, string? print)
    {
        ForgetCalls(world);
        var before = Heap();
        var idle = Ticks(world, 1000, []);
        var runs = new List<DungeonRun>(Runs);
        var players = new List<PlayerEntity>(Runs * PlayersPerRun);
        for (var i = 0; i < Runs; i++)
        {
            var copy = world.World.MakeCopy("test_map", 0) ?? throw new InvalidOperationException("no copy free");
            var run = new DungeonRun(copy, file, world.Now, Guid.NewGuid(), world.World, new Random(i), TimeSpan.FromSeconds(60))
            {
                WorkPercent = 1, PhaseActs = 1, MostAtOnce = Math.Max(60, PerRun)
            };
            copy.Rules = run;
            runs.Add(run);
            for (var j = 0; j < PlayersPerRun; j++)
            {
                var data = new PlayerData { Id = id++, Name = $"P{id}", PlayerClass = EPlayerClassGendered.NINJA_FEMALE, PositionX = 40_000, PositionY = 40_000 };
                var connection = new FakeConnection(world.Get<IServerBase>()) { Packets = null };
                var player = ActivatorUtilities.CreateInstance<PlayerEntity>(world.Get<IServiceProvider>(), world.World, data, connection);
                connection.Player = player;
                var at = DungeonManager.Corner(copy, 500, 500);
                world.World.Enter(data.Id, copy, at, (40_000, 40_000));
                world.World.SpawnEntity(player);
                player.Health = 1_000_000_000; // nobody dies: the load stays the same all the way
                players.Add(player);
            }
        }

        var busy = Ticks(world, seconds * 100, runs);
        var during = Heap();
        var monsters = runs.Sum(r => r.Copy.Entities.OfType<MonsterEntity>().Count());

        foreach (var player in players)
        {
            world.World.DespawnEntity(player);
            player.Dispose();
        }

        foreach (var run in runs) run.Copy.Closing = true;
        for (var i = 0; i < 100 && world.World.Copies.Count > 0; i++) world.Tick(10);
        var copiesLeft = world.World.Copies.Count;
        runs.Clear();
        players.Clear();
        world.Tick(10);
        ForgetCalls(world);

        if (print is null) return;
        Console.WriteLine($"{print}: {Runs} runs, {Runs * PlayersPerRun} players, {monsters} monsters, {copiesLeft} copies left");
        Console.WriteLine($"  tick ms with no run: {idle}");
        Console.WriteLine($"  tick ms with the runs: {busy}");
        Console.WriteLine($"  heap MB: before {before:F1}, during {during:F1}, after {Heap():F1}");
    }

    private static string Ticks(TickWorld world, int count, List<DungeonRun> runs)
    {
        var times = new double[count];
        for (var i = 0; i < count; i++)
        {
            var start = Stopwatch.GetTimestamp();
            world.Tick(10, ctx =>
            {
                foreach (var run in runs) run.Step(ctx);
            });
            times[i] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        }

        var worst = Array.IndexOf(times, times.Max());
        Array.Sort(times);
        return $"mean {times.Average():F3}, p99 {times[(int)(count * 0.99)]:F3}, max {times[^1]:F3} at tick {worst}, over 20 ms: {times.Count(t => t > 20)}";
    }

    // the test world's doubles keep every call they get: without this the heap grows with each round, and that is not the server's memory
    private static void ForgetCalls(TickWorld world)
    {
        world.Get<IMonsterManager>().ClearReceivedCalls();
        world.Get<ICacheManager>().ClearReceivedCalls();
        world.Get<IHostEnvironment>().ClearReceivedCalls();
    }

    private static double Heap()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        return GC.GetTotalMemory(forceFullCollection: true) / 1024d / 1024d;
    }
}
