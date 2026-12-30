using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Entities;
using Pallasite.Game;
using Pallasite.Game.World;
using Pallasite.Game.World.Entities;

namespace Pallasite.LoadTest;

// The measurement of the respawn ceiling of groups without a leader (S2-119): `ceiling` on the command line. The server
// child has one map of 6 x 6 units with places of a group of 4 spread over it, as Game.Benchmarks `ceiling`. Only the
// leaders are killed, on the tick, until no place fills any more; then the tick is measured while the bots walk

/// <summary>The server side: the places, the group, the run animation and the two steps asked for on stdin</summary>
internal static class CeilingServe
{
    private const int GroupVnum = 7, RespawnSeconds = 5;

    /// <summary>The side of the square the places and the walkers are spread over, in map units</summary>
    private const int Ground = 153_600;

    public static Dictionary<string, string?> Settings(Options o) => new()
    {
        ["Game:Respawn:Classic"] = "true",
        ["Game:Respawn:MaxLeaderlessGroups"] = o.Ceiling.ToString(CultureInfo.InvariantCulture)
    };

    public static void Prepare(string dataDir, string mapName, Options o, IServiceCollection services)
    {
        File.WriteAllText(Path.Combine(dataDir, "group.txt"),
            $"Group\tdogs\n{{\n\tVnum\t{GroupVnum}\n\tLeader\tdog\t{Serve.WildDog}\n" +
            string.Concat(Enumerable.Range(1, 3).Select(i => $"\t{i}\tdog\t{Serve.WildDog}\n")) + "}\n");
        // each place anywhere on the ground (coordinates in 100s of units from the map origin)
        const int half = Ground / 200;
        File.WriteAllText(Path.Combine(dataDir, "maps", mapName, "regen.txt"), string.Concat(Enumerable.Repeat(
            $"g\t{half}\t{half}\t{half}\t{half}\t0\t0\t{RespawnSeconds}s\t100\t1\t{GroupVnum}\n", o.Places)));
        services.Replace(ServiceDescriptor.Singleton<IAnimationManager>(new Run()));
    }

    /// <summary>Where walker <paramref name="index"/> stands, from the map origin: a grid over the ground</summary>
    public static (int X, int Y) Home(int index, int walkers)
    {
        var side = (int)Math.Ceiling(Math.Sqrt(walkers));
        return (Ground * (index % side * 2 + 1) / (side * 2), Ground * (index / side * 2 + 1) / (side * 2));
    }

    /// <summary>"place": the walkers to their homes. "kill": every standing leader. Both answer with the monsters on the map</summary>
    public static async Task<string> RunAsync(IHost host, string step, Options o)
    {
        var world = host.Services.GetRequiredService<Pallasite.API.Game.World.IWorld>();
        var answer = "";
        await host.Services.GetRequiredService<SimulationThread>().RunAsync(() =>
        {
            var map = (Map)((PlayerEntity)world.GetPlayer("Lt0")!).Map!;
            if (step == "place")
            {
                for (var i = 0; i < o.Bots; i++)
                {
                    if (world.GetPlayer("Lt" + i) is not PlayerEntity player) continue;
                    var (x, y) = Home(i, o.Bots);
                    player.Move((int)map.Position.X + x, (int)map.Position.Y + y);
                }
            }

            var monsters = map.Entities.OfType<MonsterEntity>().ToArray();
            var killed = 0;
            if (step == "kill")
            {
                foreach (var monster in monsters)
                {
                    if (monster.Dead || monster.Group?.Leader != monster) continue;
                    monster.Die();
                    killed++;
                }
            }

            // the walkers the server has on the move, and near their homes: a refused step would leave them behind
            var (walking, home) = (0, 0);
            for (var i = 0; i < o.Bots; i++)
            {
                if (world.GetPlayer("Lt" + i) is not PlayerEntity player) continue;
                if (player.State == EEntityState.MOVING) walking++;
                var (x, y) = Home(i, o.Bots);
                if (Math.Abs(player.PositionX - (int)map.Position.X - x) <= 1500 && Math.Abs(player.PositionY - (int)map.Position.Y - y) <= 500) home++;
            }

            answer = string.Create(CultureInfo.InvariantCulture, $"{monsters.Length} {killed} {walking} {home}");
            return Task.CompletedTask;
        });
        return answer;
    }

    /// <summary>A run of 500 units a second for players and monsters: with no animation every walk would arrive at once</summary>
    private sealed class Run : IAnimationManager, ILoadable
    {
        private readonly Animation _run = new(1, 0, -500, 0);

        public Task LoadAsync(CancellationToken token = default) => Task.CompletedTask;

        public Animation? GetAnimation(uint id, AnimationType type, AnimationSubType subType) =>
            type == AnimationType.ATTACK ? null : _run;
    }
}

/// <summary>The client side: the bots log in, go to their homes and walk to and fro, 2 s each way, until the end</summary>
internal static class CeilingRun
{
    /// <summary>The count of monsters unchanged for this long: every place is at its ceiling</summary>
    private static readonly TimeSpan Stable = TimeSpan.FromSeconds(30);

    public static async Task<int> RunAsync(Options o)
    {
        var server = await ServerProcess.StartAsync(o);
        var bots = Enumerable.Range(0, o.Bots).Select(i => new LoadRun.Bot(i)).ToArray();
        await Console.Error.WriteLineAsync($"Connecting {o.Bots} bots, {o.Ramp} per second...");
        await Task.WhenAll(bots.Select(b => LoadRun.LoginAsync(b, o, server.Auth, server.Game, null)));
        var online = bots.Where(b => b.Client is not null).ToArray();
        if (bots[0].Client is null) throw new InvalidOperationException("the first bot did not get in");

        var places = await server.CommandAsync("CEILING place");
        await Console.Error.WriteLineAsync($"placed; monsters {places}");
        using var stop = new CancellationTokenSource();
        var errors = 0;
        var walks = online.Select(b => WalkAsync(b, o, () => Interlocked.Increment(ref errors), stop.Token)).ToArray();

        // only the leaders die, until no place fills any more
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var (monsters, since) = (0, clock.Elapsed);
        while (clock.Elapsed - since < Stable)
        {
            var now = int.Parse((await server.CommandAsync("CEILING kill")).Split(' ')[0], CultureInfo.InvariantCulture);
            if (now != monsters) (monsters, since) = (now, clock.Elapsed);
            if (clock.Elapsed > TimeSpan.FromMinutes(10)) throw new InvalidOperationException($"no ceiling after 10 minutes, {now} monsters");
            await Task.Delay(TimeSpan.FromSeconds(1));
        }

        await Console.Error.WriteLineAsync($"ceiling after {clock.Elapsed.TotalSeconds - Stable.TotalSeconds:0} s: {monsters} monsters");
        server.Send("MARK steady");
        await Task.Delay(TimeSpan.FromSeconds(o.WindowSeconds));
        server.Send("MARK after");
        var end = (await server.CommandAsync("CEILING count")).Split(' ');
        await stop.CancelAsync();
        await Task.WhenAll(walks);
        var result = await server.StopAsync();
        foreach (var bot in online) await bot.Client!.DisposeAsync();
        if (result is null)
        {
            await Console.Error.WriteLineAsync("the server ended early: " + server.ExitInfo);
            return 1;
        }

        var w = result.Windows.Single(x => x.Name == "steady");
        var ticksPerSecond = w.TickDuration.Count / w.Seconds;
        Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"CEILINGRUN ceiling={o.Ceiling} places={o.Places} bots={online.Length}/{o.Bots} walking={end[2]} atHome={end[3]} " +
            $"monsters={monsters}/{end[0]} perPlace={monsters / (double)o.Places:0.0} seconds={w.Seconds:0} ticks={w.TickDuration.Count} " +
            $"tickMs p50={w.TickDuration.P50:0.000} p95={w.TickDuration.P95:0.000} p99={w.TickDuration.P99:0.000} max={w.TickDuration.Max:0.000} " +
            $"periodMs p99={w.TickInterval.P99:0.00} late50={w.IntervalsOver50Ms} cpuPct={w.CpuPercent:0} gc={w.Gen0}/{w.Gen1}/{w.Gen2} " +
            $"gcPauseMs={w.GcPauseMs:0} allocMBps={w.AllocatedMbPerSecond:0.00} allocBytesPerTick={w.AllocatedMbPerSecond * 1048576 / ticksPerSecond:0} " +
            $"sentBytesPerBotPerSecond={w.BytesSent / w.Seconds / online.Length:0} peakMemMB={result.PeakWorkingSetMb:0} " +
            $"warnings={result.Warnings} errors={result.Errors} botErrors={errors} p99Under5ms={(w.TickDuration.P99 <= 5 ? "yes" : "NO")}"));
        foreach (var (key, count, _) in result.Logs.Take(4)) await Console.Error.WriteLineAsync($"  server {count}x {key}");
        return 0;
    }

    private static async Task WalkAsync(LoadRun.Bot bot, Options o, Action failed, CancellationToken ct)
    {
        var (x, y) = CeilingServe.Home(bot.Index, o.Bots);
        x += Serve.MapX;
        y += Serve.MapY;
        bot.Position = (x, y);
        try
        {
            await Task.Delay(bot.Index * 2000 / o.Bots, ct); // their turns spread over a walk
            while (!ct.IsCancellationRequested)
            {
                await LoadRun.RunToAsync(bot, x + 1000, y, ct);
                await LoadRun.RunToAsync(bot, x, y, ct);
                LoadRun.ReadInbox(bot);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        catch (Exception e)
        {
            failed();
            await Console.Error.WriteLineAsync($"bot {bot.Index}: {Errors.Key(e)}".AsMemory(), CancellationToken.None);
        }
    }
}
