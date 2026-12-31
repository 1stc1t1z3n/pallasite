using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Pallasite.API;
using Pallasite.API.Game.Guild;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Skills;
using Pallasite.API.Packets;
using Pallasite.API.Packets.Quest;
using Pallasite.Game;
using Pallasite.Game.Extensions;
using Pallasite.Game.GuildWars;
using Pallasite.Game.Persistence;
using Pallasite.Game.Persistence.Entities.Guilds;
using Pallasite.Game.World;
using Pallasite.Game.World.Entities;

namespace Pallasite.LoadTest;

// The measurement of the guild war on a map of its own (docs/design/guilds/guild-war-maps.md, WM-8): `guildwar` on the command line. The bots of the
// fighters and their fight are the ones of War.cs; the watchers come in through the Battle Bailiff, as a client does

/// <summary>Where things are, in the units of the arena map from its origin</summary>
internal static class GuildWarPlaces
{
    /// <summary>The landing place of the guild with the lower number (the first one made), by the rules of the war</summary>
    public static readonly (int X, int Y) FirstLanding = (4_800, 5_200);

    /// <summary>
    /// Where the fighters are put to fight: all on the watchers' place, as the kingdom war lands everybody on one spot, so that everybody is in
    /// everybody's view and within reach. Each step of the fight stays within 300 of it
    /// </summary>
    public static readonly (int X, int Y) Meet = (14_100, 11_700);
}

/// <summary>The server side: the arena map, its settings, the two guilds and the steps asked for on stdin</summary>
internal static class GuildWarServe
{
    private const string Arena = "gwar_arena";
    private const string First = "GwRed", Second = "GwBlue";

    /// <summary>Fighters moved in one tick, and the pause before the next ones: players answer their question one after the other, not at once</summary>
    private const int EnteredPerTick = 5;

    private static readonly TimeSpan BetweenEntries = TimeSpan.FromMilliseconds(100);

    public static string Atlas => $"{Arena} 2048000 0 4 4\n";

    public static Dictionary<string, string?> Settings => new() { ["maps:1"] = Arena };

    public static void Prepare(string dataDir, IServiceCollection services)
    {
        File.WriteAllText(Path.Combine(dataDir, "skilltable.txt"), WarServe.SkillTable);
        services.PostConfigure<GameOptions>(o =>
        {
            o.Guild.WarMapsEnabled = true;
            o.Guild.WarArenaMap = Arena;
            o.Guild.WarMinMembers = 1;
            o.Guild.WarCommandSeconds = 0;
            o.Guild.WarMapReadySeconds = 1;
            o.Guild.WarStartSeconds = 2;
            o.Guild.WarArenaKills = 10_000; // the most: no score ends the measurement
            o.Guild.WarWatchNpcs = [Serve.WildDog]; // the seed has no NPC: a dog is the Battle Bailiff
            o.Portals.WarpSeconds = 0;
        });
    }

    /// <summary>One step on the tick; returns the state of the war after it</summary>
    public static async Task<string> RunAsync(IHost host, string step, Options o)
    {
        var world = (World)host.Services.GetRequiredService<Pallasite.API.Game.World.IWorld>();
        var wars = host.Services.GetRequiredService<GuildWarManager>();
        var tick = host.Services.GetRequiredService<SimulationThread>();
        var state = "";

        Task OnTheTickAsync(Action change) => tick.RunAsync(() =>
        {
            change();
            var war = wars.Wars.Count > 0 ? wars.Wars[0] : null;
            var inside = war?.Copy?.Entities.OfType<PlayerEntity>().ToList() ?? [];
            state = string.Create(CultureInfo.InvariantCulture,
                $"{war?.Status.ToString() ?? "none"} fighters={inside.Count(x => !x.WarWatching)} watchers={inside.Count(x => x.WarWatching)} score={war?.ScoreA ?? 0}:{war?.ScoreB ?? 0}");
            return Task.CompletedTask;
        });

        PlayerEntity? Fighter(int i) => world.GetPlayer("Lt" + i) as PlayerEntity;

        switch (step)
        {
            case "guilds":
                await MakeGuildsAsync(host, o, Fighter, tick);
                await OnTheTickAsync(() =>
                {
                    for (var i = 0; i < o.Bots; i++)
                    {
                        if (Fighter(i) is not { } player) continue;
                        player.SetPoint(EPoint.LEVEL, 30); // a skill group is for level 5 and up
                        player.Skills.SetSkillGroup(ESkillGroup.BRANCH_A);
                        player.Skills.SetLevel(ESkill.SWORD_SPIN, ESkillLevel.NORMAL17);
                    }
                });
                break;
            case "join":
                for (var first = 0; first < o.Bots; first += EnteredPerTick)
                {
                    var from = first;
                    await OnTheTickAsync(() =>
                    {
                        for (var i = from; i < Math.Min(o.Bots, from + EnteredPerTick); i++)
                        {
                            if (Fighter(i) is { } player) wars.Join(player); // what a yes to the question does
                        }
                    });
                    await Task.Delay(BetweenEntries);
                }

                break;
            case "meet":
                // a few at a time, as they go in: all of them put into each other's view in one tick is no thing a war does
                for (var first = 0; first < o.Bots; first += EnteredPerTick)
                {
                    var from = first;
                    await OnTheTickAsync(() =>
                    {
                        var origin = wars.Wars[0].Copy!.Position;
                        var (x, y) = GuildWarPlaces.Meet;
                        for (var i = from; i < Math.Min(o.Bots, from + EnteredPerTick); i++) Fighter(i)?.PlaceAt((int)origin.X + x, (int)origin.Y + y);
                    });
                    await Task.Delay(BetweenEntries);
                }

                break;
            case "bailiff":
                // asked of the server: in the crowded town a watcher's inbox drops the spawn of the dog before he looks for it
                await tick.RunAsync(() =>
                {
                    var town = (Map)world.GetMapAt(475_000, 966_100)!;
                    state = town.Entities.OfType<MonsterEntity>().First().Vid.ToString(CultureInfo.InvariantCulture);
                    return Task.CompletedTask;
                });
                break;
            default: // "state"
                await OnTheTickAsync(() => { });
                break;
        }

        return state;
    }

    /// <summary>
    /// Two guilds of half the fighters each. The members are written straight into the database: a guild takes at most 70 (88 with its altar),
    /// and the measurement asks for 100
    /// </summary>
    private static async Task MakeGuildsAsync(IHost host, Options o, Func<int, PlayerEntity?> fighter, SimulationThread tick)
    {
        var players = Enumerable.Range(0, o.Bots).Select(fighter).ToArray();
        using var scope = host.Services.CreateScope();
        var guilds = scope.ServiceProvider.GetRequiredService<IGuildManager>();
        var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
        foreach (var side in (int[])[0, 1])
        {
            var leader = players[side] ?? throw new InvalidOperationException("A leader is not in the game");
            var guild = await guilds.CreateGuildAsync(side == 0 ? First : Second, leader.Player.Id);
            var members = players.Where((p, i) => p is not null && i % 2 == side && i != side).Select(p => p!.Player.Id).ToList();
            db.Set<GuildMember>().AddRange(members.Select(id => new GuildMember { PlayerId = id, GuildId = guild.Id, RankPosition = 15 }));
            await db.SaveChangesAsync();
            await db.Players.Where(x => members.Contains(x.Id)).ExecuteUpdateAsync(x => x.SetProperty(p => p.GuildId, guild.Id));
        }

        foreach (var player in players)
        {
            if (player is not null) await tick.RunAsync(player.RefreshGuildAsync);
        }
    }
}

/// <summary>The client side: the fighters declare, go in and fight; the watchers ask the Battle Bailiff, go in and look</summary>
internal static class GuildWarRun
{
    private sealed class Watcher(LoadRun.Bot bot)
    {
        public LoadRun.Bot Bot { get; } = bot;
        public (int X, int Y) Home { get; set; }
        public bool In { get; set; }

        /// <summary>Moves of others it was told of: 0 in all means it sees nothing of the fight</summary>
        public long Seen { get; set; }
    }

    public static async Task<int> RunAsync(Options o)
    {
        var server = await ServerProcess.StartAsync(o);
        var bots = Enumerable.Range(0, o.Accounts).Select(i => new LoadRun.Bot(i)).ToArray();
        await Console.Error.WriteLineAsync($"Connecting {o.Accounts} bots, {o.Ramp} per second...");
        using var slots = o.ConcurrentLogins > 0 ? new SemaphoreSlim(o.ConcurrentLogins) : null;
        await Task.WhenAll(bots.Select(b => LoadRun.LoginAsync(b, o, server.Auth, server.Game, slots)));
        var failures = bots.Count(b => b.Client is null);
        var fighters = bots.Take(o.Bots).Where(b => b.Client is not null).Select(b => new WarRun.Fighter(b)).ToArray();
        var watchers = bots.Skip(o.Bots).Where(b => b.Client is not null).Select(b => new Watcher(b)).ToArray();
        if (fighters.Length < 2 || fighters[0].Bot.Index != 0 || fighters[1].Bot.Index != 1)
            throw new InvalidOperationException("The two leaders are not in the game");

        async Task<string> StepAsync(string name, bool say = true)
        {
            var state = await server.CommandAsync("WAR " + name);
            if (say) await Console.Error.WriteLineAsync($"{name}: {state}");
            return state;
        }

        async Task UntilAsync(string status)
        {
            var until = DateTime.UtcNow.AddMinutes(2);
            while (!(await StepAsync("state", say: false)).StartsWith(status, StringComparison.Ordinal))
            {
                if (DateTime.UtcNow > until) throw new TimeoutException("The war did not reach " + status);
                await Task.Delay(200);
            }
        }

        server.Send("MARK setup");
        await StepAsync("guilds");
        await fighters[0].Bot.Client!.ChatAsync("/war GwBlue 1");
        await UntilAsync("Declared");
        await fighters[1].Bot.Client!.ChatAsync("/war GwRed");
        await UntilAsync("OnWar");

        var seenFrom = fighters[5].Bot.Client!.PacketLog.Count;
        server.Send("MARK enter");
        var warps = fighters.Select(f => WarRun.FollowAsync(f, "join")).ToArray();
        await StepAsync("join");
        failures += (await Task.WhenAll(warps)).Count(arrived => !arrived);

        using var stop = new CancellationTokenSource();
        var watching = new List<Task>();
        if (watchers.Length > 0)
        {
            var bailiff = uint.Parse(await StepAsync("bailiff"), CultureInfo.InvariantCulture);
            server.Send("MARK watch");
            var entries = watchers.Select((w, i) => EnterAsync(w, bailiff, TimeSpan.FromMilliseconds(i * 100))).ToArray();
            failures += (await Task.WhenAll(entries)).Count(ok => !ok);
            watching.AddRange(watchers.Where(w => w.In).Select(w => WatchAsync(w, o, stop.Token)));
        }

        server.Send("MARK meet");
        await StepAsync("meet");
        // from where the first guild landed, the origin of the copy
        var meet = (fighters[0].Home.X - GuildWarPlaces.FirstLanding.X + GuildWarPlaces.Meet.X,
            fighters[0].Home.Y - GuildWarPlaces.FirstLanding.Y + GuildWarPlaces.Meet.Y);
        foreach (var fighter in fighters) fighter.Home = fighter.Bot.Position = meet;

        server.Send("MARK idle");
        await Task.Delay(TimeSpan.FromSeconds(o.IdleSeconds));
        await StepAsync("state");
        foreach (var watcher in watchers) watcher.Seen = 0;
        server.Send("MARK fight");
        var fights = fighters.Where(f => !f.Out).Select(f => WarRun.FightAsync(f, fighters, i => i % 2, o, stop.Token)).ToArray();
        await Task.Delay(TimeSpan.FromSeconds(o.FightSeconds));
        server.Send("MARK after");
        var atTheEnd = await StepAsync("state");
        await stop.CancelAsync();
        failures += (await Task.WhenAll(fights)).Count(ok => !ok);
        await Task.WhenAll(watching);

        var result = await server.StopAsync();
        foreach (var bot in bots)
        {
            if (bot.Client is not null) await bot.Client.DisposeAsync();
        }

        var inv = CultureInfo.InvariantCulture;
        Console.WriteLine();
        Console.WriteLine(string.Create(inv,
            $"Guild war, {o.Bots} fighters, {o.Watchers} watchers, {o.FightSeconds} s of fight, {Environment.ProcessorCount} processors"));
        if (result is null)
        {
            Console.WriteLine("No result from the server. " + server.ExitInfo);
            return 1;
        }

        WarRun.PrintWindows(result);
        Console.WriteLine($"At the end of the fight: {atTheEnd}. Damage packets the fighters saw: {fighters.Sum(f => f.Hits)}. Falls: {fighters.Sum(f => f.Bot.Deaths)}. " +
                          $"Moves a watcher saw in the fight, mean: {(watchers.Length == 0 ? 0 : watchers.Sum(w => w.Seen) / watchers.Length)}. " +
                          $"Bots that failed a step: {failures}. Server warnings {result.Warnings}, errors {result.Errors}, slow ticks {result.SlowTicks}.");
        foreach (var entry in result.Logs) Console.WriteLine($"  {entry.Count}x {entry.Key}");
        return failures == 0 && result is { Errors: 0 } ? 0 : 1;
    }

    /// <summary>Clicks the Battle Bailiff, takes the first war of his list and follows the warp; false when it did not get in</summary>
    private static async Task<bool> EnterAsync(Watcher watcher, uint bailiff, TimeSpan after)
    {
        var bot = watcher.Bot;
        try
        {
            await Task.Delay(after);
            await bot.Client!.SendAsync(new ClickNpc { Vid = bailiff });
            await bot.Client.WaitForAsync<QuestScript>(null, TimeSpan.FromSeconds(30));
            await bot.Client.SendAsync(new QuestAnswer { Answer = 0 });
            var warp = await bot.Client.FollowWarpAsync(TimeSpan.FromMinutes(3));
            bot.Monsters.Clear();
            watcher.Home = bot.Position = (warp.PositionX, warp.PositionY);
            watcher.In = true;
            return true;
        }
        catch (Exception e)
        {
            var said = "";
            while (bot.Client!.TryTake<ChatOutcoming>(null, out var line)) said = line.Message;
            await Console.Error.WriteLineAsync($"bot {bot.Index}, watch: {e.Message} [{said}]");
            return false;
        }
    }

#pragma warning disable CA5394 // seeded per bot on purpose: the same scenario on every run
    /// <summary>A watcher walks a little and reads what it is sent</summary>
    private static async Task WatchAsync(Watcher watcher, Options o, CancellationToken ct)
    {
        var bot = watcher.Bot;
        var rng = new Random(bot.Index);
        try
        {
            while (true)
            {
                await Task.Delay(o.MoveMs / 2 + rng.Next(o.MoveMs), ct);
                while (bot.Client!.TryTake<CharacterMoveOut>(null, out _)) watcher.Seen++;
                LoadRun.ReadInbox(bot);
                await LoadRun.MoveAsync(bot, watcher.Home.X + rng.Next(-300, 301), watcher.Home.Y + rng.Next(-300, 301), ct);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
    }
#pragma warning restore CA5394
}
