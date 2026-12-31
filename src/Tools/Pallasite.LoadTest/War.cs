using System.Diagnostics;
using System.Diagnostics.Tracing;
using System.Globalization;
using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Skills;
using Pallasite.API.Packets;
using Pallasite.Game;
using Pallasite.Game.Extensions;
using Pallasite.Game.KingdomWar;
using Pallasite.Game.World;
using Pallasite.Game.World.Entities;

namespace Pallasite.LoadTest;

// The measurement of the kingdom war (docs/design/combat/kingdom-war.md, KW-8): `war` on the command line. The server child is
// the one of Serve.cs with the war's maps; the steps of the war are run on its tick, the bots follow them

/// <summary>The server side: its two maps, its file and settings, and the steps asked for on stdin</summary>
internal static class WarServe
{
    private const string Access = "war_access", Holy = "war_holy";

    /// <summary>Players signed up in one step of the tick</summary>
    private const int EnteredPerTick = 5;

    // Sword Spin with a small fixed hit, so that the fight lasts: around its user, 5 victims within 500
    internal const string SkillTable =
        "2\tSwordSpin\t1\t1\t40\t0\tNONE\t-100\t0\t0\t0\t0\t-100\t0\tATTACK,SELF_ONLY,SPLASH\t\tNONE\t0\t0\t\t0\t0\tMELEE\t5\t1\t0\t500\n";

    public static string Atlas => $"{Access} 2048000 0 4 4\n{Holy} 2252800 0 4 4\n";

    public static Dictionary<string, string?> Settings => new() { ["maps:1"] = Access, ["maps:2"] = Holy };

    public static void Prepare(string dataDir, IServiceCollection services)
    {
        File.WriteAllText(Path.Combine(dataDir, "skilltable.txt"), SkillTable);
        services.PostConfigure<GameOptions>(o =>
        {
            o.Maps.Closed = [Access, Holy];
            o.Restart.HereSeconds = 1;
            o.Portals.WarpSeconds = 0; // the bots are signed up right after their login
        });
    }

    /// <summary>After the start, so that the server asks for no file and no NPC protos of its own</summary>
    public static Task ConfigureAsync(IHost host, Options o)
    {
        var war = host.Services.GetRequiredService<KingdomWarService>();
        var options = host.Services.GetRequiredService<IOptions<GameOptions>>().Value.KingdomWar;
        (options.Enabled, options.MinLevel, options.MaxLevel, options.Places) = (true, 1, 99, Math.Min(300, (o.Bots + 2) / 3));
        (options.GateSeconds, options.Falls, options.RoundPoints) = (1, 20, 10_000);
        (options.AccessMinutes, options.RoundOneMinutes, options.RoundTwoMinutes) = (240, 240, 240);

        AccessGround Ground() => new(Access, new WarSpot(50, 50), [new WarSpawn(Serve.WildDog, 200, 200, o.GroundMonsters)],
            new WarSpawn(Serve.WildDog, 300, 300), new WarNpc(Serve.WildDog, 310, 300));
        var start = new WarSpot(100, 100); // one spot for the three kingdoms: everybody in one view
        return host.Services.GetRequiredService<SimulationThread>().RunAsync(() =>
        {
            war.File = new KingdomWarFile(Serve.WildDog, Serve.Sword,
                new KingdomSpots<AccessGround>(Ground(), Ground(), Ground()),
                new HolyLand(Holy, new KingdomSpots<WarSpot>(start, start, start), [new WarSpawn(Serve.WildDog, 105, 105, o.LandMonsters)],
                    90, new WarSpawn(Serve.WildDog, 110, 110)));
            return Task.CompletedTask;
        });
    }

    /// <summary>One step of the war on the tick; returns the state of the war after it</summary>
    public static async Task<string> RunAsync(IHost host, string step, Options o)
    {
        var war = host.Services.GetRequiredService<KingdomWarService>();
        var world = host.Services.GetRequiredService<Pallasite.API.Game.World.IWorld>();
        var tick = host.Services.GetRequiredService<SimulationThread>();
        var state = "";

        Task OnTheTickAsync(Action change) => tick.RunAsync(() =>
        {
            change();
            state = war.State;
            return Task.CompletedTask;
        });

        switch (step)
        {
            case "open":
                await OnTheTickAsync(() => war.Open());
                break;
            case "enter":
                for (var first = 0; first < o.Bots; first += EnteredPerTick)
                {
                    var from = first;
                    await OnTheTickAsync(() =>
                    {
                        for (var i = from; i < Math.Min(o.Bots, from + EnteredPerTick); i++)
                        {
                            if (world.GetPlayer("Lt" + i) is not PlayerEntity player) continue;
                            (player.Empire, player.Player.Empire) = ((EEmpire)(i % 3 + 1), (EEmpire)(i % 3 + 1));
                            player.SetPoint(EPoint.LEVEL, 30); // a skill group is for level 5 and up
                            player.Skills.SetSkillGroup(ESkillGroup.BRANCH_A);
                            player.Skills.SetLevel(ESkill.SWORD_SPIN, ESkillLevel.NORMAL17);
                            war.Enter(player);
                        }
                    });
                }

                break;
            case "gates":
                await OnTheTickAsync(() =>
                {
                    foreach (var ground in war.Current!.Grounds.Values) war.OpenGate(ground);
                });
                break;
            case "round2":
                await OnTheTickAsync(() => war.EndRoundOne(war.Current!));
                break;
        }

        return state;
    }
}

/// <summary>What the server's sockets have sent, from the runtime's own counter (read at most 0.1 s late)</summary>
internal sealed class SentBytes : EventListener
{
    private long _total;

    public long Total => Interlocked.Read(ref _total);

    protected override void OnEventSourceCreated(EventSource eventSource)
    {
        if (eventSource.Name == "System.Net.Sockets")
            EnableEvents(eventSource, EventLevel.Informational, EventKeywords.All,
                new Dictionary<string, string?> { ["EventCounterIntervalSec"] = "0.1" });
    }

    protected override void OnEventWritten(EventWrittenEventArgs eventData)
    {
        if (eventData.EventName != "EventCounters" || eventData.Payload?[0] is not IDictionary<string, object> counter) return;
        if (counter["Name"] is "bytes-sent") Interlocked.Exchange(ref _total, Convert.ToInt64(counter["Mean"], CultureInfo.InvariantCulture));
    }
}

/// <summary>The client side: the bots log in, follow the war's steps and fight on the Holy Land; the server's windows are printed</summary>
internal static class WarRun
{
    private static readonly TimeSpan WarpTimeout = TimeSpan.FromMinutes(3);

    internal sealed class Fighter(LoadRun.Bot bot)
    {
        public LoadRun.Bot Bot { get; } = bot;
        public (int X, int Y) Home { get; set; }
        public bool Out { get; set; }

        /// <summary>Hits it saw, its own and those around: 0 in all means the spins do nothing</summary>
        public long Hits { get; set; }
    }

    public static async Task<int> RunAsync(Options o)
    {
        var server = await ServerProcess.StartAsync(o);
        var bots = Enumerable.Range(0, o.Bots).Select(i => new LoadRun.Bot(i)).ToArray();
        await Console.Error.WriteLineAsync($"Connecting {o.Bots} bots, {o.Ramp} per second...");
        using var slots = o.ConcurrentLogins > 0 ? new SemaphoreSlim(o.ConcurrentLogins) : null;
        await Task.WhenAll(bots.Select(b => LoadRun.LoginAsync(b, o, server.Auth, server.Game, slots)));
        var fighters = bots.Where(b => b.Client is not null).Select(b => new Fighter(b)).ToArray();
        var failures = o.Bots - fighters.Length;

        async Task<string> StepAsync(string name)
        {
            server.Send("MARK " + name);
            var state = await server.CommandAsync("WAR " + name);
            await Console.Error.WriteLineAsync($"{name}: {state}");
            return state;
        }

        // the bots wait for their warp while the server moves them: the step's window ends when all have arrived
        async Task MoveAsync(string name)
        {
            var warps = fighters.Where(f => !f.Out).Select(f => FollowAsync(f, name)).ToArray();
            await StepAsync(name);
            failures += (await Task.WhenAll(warps)).Count(arrived => !arrived);
        }

        server.Send("MARK open");
        await Console.Error.WriteLineAsync("open: " + await server.CommandAsync("WAR open"));
        await Task.Delay(TimeSpan.FromSeconds(3));
        await MoveAsync("enter");
        server.Send("MARK idle");
        await Task.Delay(TimeSpan.FromSeconds(o.IdleSeconds));
        await MoveAsync("gates");

        server.Send("MARK fight");
        using var stop = new CancellationTokenSource();
        var fights = fighters.Where(f => !f.Out).Select(f => FightAsync(f, fighters, i => i % 3, o, stop.Token)).ToArray();
        await Task.Delay(TimeSpan.FromSeconds(o.FightSeconds));
        await StepAsync("round2");
        await Task.Delay(TimeSpan.FromSeconds(Math.Max(5, o.FightSeconds / 2)));
        await stop.CancelAsync();
        failures += (await Task.WhenAll(fights)).Count(ok => !ok);

        var result = await server.StopAsync();
        foreach (var fighter in fighters) await fighter.Bot.Client!.DisposeAsync();

        Print(o, result, fighters.Sum(f => f.Hits), fighters.Sum(f => f.Bot.Deaths), failures, server.ExitInfo);
        return failures == 0 && result is { Errors: 0 } ? 0 : 1;
    }

    /// <summary>The bot waits to be moved and arrives; false, and out of the scenario, when it is not</summary>
    internal static async Task<bool> FollowAsync(Fighter f, string step)
    {
        try
        {
            var warp = await f.Bot.Client!.FollowWarpAsync(WarpTimeout);
            Arrived(f, warp.PositionX, warp.PositionY);
            return true;
        }
        catch (Exception e)
        {
            // what the server told him says why it did not move him
            var said = "";
            while (f.Bot.Client!.TryTake<ChatOutcoming>(null, out var line)) said = line.Message;
            await Console.Error.WriteLineAsync($"bot {f.Bot.Index}, {step}: {e.Message} [{said}]");
            f.Out = true;
            return false;
        }
    }

    private static void Arrived(Fighter fighter, int x, int y)
    {
        var bot = fighter.Bot;
        while (bot.Client!.TryTake<CharacterDetails>(null, out var details)) bot.Vid = details.Vid;
        fighter.Home = bot.Position = (x, y);
    }

#pragma warning disable CA5394 // seeded per bot on purpose: the same scenario on every run
    /// <summary>Once a second or so: a step near where it arrived and a Sword Spin with its hits, as the client reports them; up again after a fall. False when something failed</summary>
    internal static async Task<bool> FightAsync(Fighter fighter, Fighter[] all, Func<int, int> side, Options o, CancellationToken ct)
    {
        var bot = fighter.Bot;
        var rng = new Random(bot.Index);
        try
        {
            while (true)
            {
                await Task.Delay(o.MoveMs / 2 + rng.Next(o.MoveMs), ct);
                if (bot.Client!.TryTake<Warp>(null, out _)) // its kingdom is out of round one
                {
                    await bot.Client.ReconnectAsync(CancellationToken.None);
                    return true;
                }

                while (bot.Client.TryTake<DamageInfo>(null, out _))
                {
                    fighter.Hits++;
                }

                LoadRun.ReadInbox(bot);
                if (bot.DiedAt is { } died)
                {
                    if (bot.Clock.Elapsed - died < TimeSpan.FromSeconds(2)) continue;
                    await bot.Client.ChatAsync("/restart_here", ct);
                    bot.DiedAt = null;
                    continue;
                }

                var (x, y) = (fighter.Home.X + rng.Next(-300, 301), fighter.Home.Y + rng.Next(-300, 301));
                await LoadRun.MoveAsync(bot, x, y, ct);
                bot.Position = (x, y);
                await bot.Client.SendAsync(new PlayerUseSkill { SkillId = (int)ESkill.SWORD_SPIN, TargetVid = 0 }, ct);

                // up to 5 of the other side, and one monster it sees
                for (var (left, tries) = (5, 0); left > 0 && tries < 20; tries++)
                {
                    var target = all[rng.Next(all.Length)];
                    if (target.Out || side(target.Bot.Index) == side(bot.Index)) continue;
                    await bot.Client.SendAsync(new Attack { Vid = target.Bot.Vid, SkillMotion = ESkill.SWORD_SPIN }, ct);
                    left--;
                }

                if (bot.Monsters.Count > 0)
                    await bot.Client.SendAsync(new Attack { Vid = bot.Monsters.Keys.ElementAt(rng.Next(bot.Monsters.Count)), SkillMotion = ESkill.SWORD_SPIN }, ct);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return true;
        }
        catch (Exception e)
        {
            await Console.Error.WriteLineAsync($"bot {bot.Index}, fight: {e.Message}", CancellationToken.None);
            return false;
        }
    }
#pragma warning restore CA5394

    private static void Print(Options o, ServerResult? result, long hits, long falls, int failures, string? exit)
    {
        var inv = CultureInfo.InvariantCulture;
        Console.WriteLine();
        Console.WriteLine(string.Create(inv,
            $"Kingdom war, {o.Bots} bots, {o.GroundMonsters} monsters a ground, {o.LandMonsters} in round two, {Environment.ProcessorCount} processors"));
        if (result is null)
        {
            Console.WriteLine("No result from the server. " + exit);
            return;
        }

        PrintWindows(result);
        Console.WriteLine($"Damage packets seen: {hits}. Falls: {falls}. Bots that failed a step: {failures}. Server warnings {result.Warnings}, errors {result.Errors}, slow ticks {result.SlowTicks}.");
        foreach (var entry in result.Logs) Console.WriteLine($"  {entry.Count}x {entry.Key}");
    }

    /// <summary>A line for each step of a war: the tick, and what was sent and allocated</summary>
    internal static void PrintWindows(ServerResult result)
    {
        var inv = CultureInfo.InvariantCulture;
        Console.WriteLine("| Step | Seconds | Ticks | Tick ms p50 / p95 / p99 / max | Sent MB | Sent MB/s | Sent KB a tick | Allocated MB/s | Allocated KB a tick | CPU % of a core | GC pause ms |");
        Console.WriteLine("|---|---|---|---|---|---|---|---|---|---|---|");
        foreach (var w in result.Windows)
        {
            var ticks = Math.Max(1, w.TickDuration.Count);
            Console.WriteLine(string.Create(inv,
                $"| {w.Name} | {w.Seconds:0.0} | {w.TickDuration.Count} | {w.TickDuration.Ms} | {w.BytesSent / 1048576.0:0.00} | {w.BytesSent / 1048576.0 / w.Seconds:0.00} | {w.BytesSent / 1024.0 / ticks:0.0} | {w.AllocatedMbPerSecond:0.0} | {w.AllocatedMbPerSecond * w.Seconds * 1024 / ticks:0.0} | {w.CpuPercent:0} | {w.GcPauseMs:0.0} |"));
        }
    }
}
