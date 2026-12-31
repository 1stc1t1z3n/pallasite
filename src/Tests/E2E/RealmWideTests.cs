using System.Globalization;
using AwesomeAssertions;
using Core.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Pallasite;
using Pallasite.API;
using Pallasite.API.Core.Timekeeping;
using Pallasite.API.Game.Guild;
using Pallasite.API.Game.Types;
using Pallasite.API.Packets;
using Pallasite.API.Packets.Guild;
using Pallasite.Caching;
using Pallasite.Caching.InMemory;
using Pallasite.Game;
using Pallasite.Game.Dungeons;
using Pallasite.Game.Extensions;
using Pallasite.Game.GuildWars;
using Pallasite.Game.World;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>C4: what counts once for the realm, on two channels with one cache and one database (docs/design/world/channels.md)</summary>
public sealed class RealmWideTests : IAsyncLifetime
{
    private const string Arena = "metin2_map_arena";
    private static readonly TimeSpan Timeout = HeadlessClient.DefaultTimeout;

    private readonly InMemoryRedisStore _shared = new(), _server = new();
    private readonly List<HeadlessClient> _bots = [];
    private TestServer _one = null!, _two = null!;

    private TestServer Server(int channel) => new()
    {
        MoreMaps = [$"{Arena} 2048000 0 4 4"],
        Dungeons = new Dictionary<string, string>
        {
            ["boss_cave.json"] = """
                {
                  "id": "boss_cave", "map": "metin2_map_a1",
                  "entry": { "npc": 101, "minLevel": 1, "maxLevel": 100, "minPlayers": 1, "maxPlayers": 8, "x": 800, "y": 800 },
                  "exit": { "map": "metin2_map_a1", "x": 654, "y": 701 },
                  "timeLimitSeconds": 600,
                  "phases": [ { "at": { "x": 800, "y": 800 }, "spawn": [ { "monster": 101, "x": 860, "y": 860 } ], "until": { "killed": "all" } } ]
                }
                """,
        },
        GameSettings = o =>
        {
            (o.Dungeons.EntryEverySeconds, o.Dungeons.ConsentSeconds, o.Dungeons.MaxLivePerAccount, o.Portals.FightSeconds, o.Portals.WarpSeconds) = (60, 0, 1, 0, 0);
            (o.Guild.WarMinMembers, o.Guild.WarCommandSeconds, o.Guild.WarMapsEnabled, o.Guild.WarArenaMap) = (1, 0, true, Arena);
            (o.Guild.WarMapReadySeconds, o.Guild.WarStartSeconds) = (1, 2);
        },
        Configuration = new Dictionary<string, string?>
        {
            ["Hosting:ChannelId"] = channel.ToString(CultureInfo.InvariantCulture),
            ["Game:Channels:0:Id"] = "1", ["Game:Channels:0:Name"] = "CH1",
            ["Game:Channels:1:Id"] = "2", ["Game:Channels:1:Name"] = "CH2",
        },
        ReplaceServices = services =>
        {
            services.RemoveAllKeyed<IRedisStore>(CacheStoreType.SHARED);
            services.AddKeyedSingleton<IRedisStore>(CacheStoreType.SHARED, _shared);
            services.RemoveAllKeyed<IRedisStore>(CacheStoreType.SERVER);
            services.AddKeyedSingleton<IRedisStore>(CacheStoreType.SERVER, _server);
            if (channel == 2) services.PostConfigureAll<DatabaseOptions>(o => o.ConnectionString = $"Data Source={_one.DatabaseFile}");
        },
    };

    public async ValueTask InitializeAsync()
    {
        await (_one = Server(1)).InitializeAsync();
        await (_two = Server(2)).InitializeAsync();
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var bot in _bots) await bot.DisposeAsync();
        await _two.DisposeAsync(); // first: it is on the database of the other
        await _one.DisposeAsync();
    }

    private async Task<HeadlessClient> EnterAsync(TestServer server, string name)
    {
        var ct = TestContext.Current.CancellationToken;
        var (bot, _) = await server.EnterGameAsync("u" + name, name, ct);
        _bots.Add(bot);
        await server.WaitOnTheTickAsync(() => server.Player(name).Map is not null, name + " on the map", ct);
        return bot;
    }

    private static Task<ChatOutcoming> SaidAsync(HeadlessClient bot, Text text, params object[] args) =>
        bot.WaitForAsync<ChatOutcoming>(c => c.Message == text.Format(Language.Pt, args), Timeout, TestContext.Current.CancellationToken);

    [Fact]
    public async Task ACopyOnOneChannel_CountsForTheAccountOnTheOther_UntilItClosesAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (here, there) = (_one.SpawnGuard(101, TestServer.StartX + 300, TestServer.StartY), _two.SpawnGuard(101, TestServer.StartX + 300, TestServer.StartY));
        var bot = await EnterAsync(_one, "Ana");
        await _one.WaitOnTheTickAsync(() => _one.Player("Ana").Map?.GetEntity(here.Vid) is not null, "the guard", ct);
        await bot.SendAsync(new ClickNpc { Vid = here.Vid }, ct);
        await _one.FollowWarpAsync("uAna", bot, "Ana", ct);
        var copy = await _one.ReadAsync(() => (Map)((PlayerEntity)_one.Player("Ana")).SpawnedOn!);
        await bot.DisposeAsync();
        await _one.WaitForTheSessionToEndAsync("uAna", ct);

        bot = await EnterAsync(_two, "Ana");
        await _two.WaitOnTheTickAsync(() => _two.Player("Ana").Map?.GetEntity(there.Vid) is not null, "the guard", ct);
        await bot.SendAsync(new ClickNpc { Vid = there.Vid }, ct);
        await SaidAsync(bot, Texts.Dungeons.TooManyOpen);
        (await _two.ReadAsync(() => _two.Services.GetRequiredService<DungeonManager>().RunningCount)).Should().Be(0);

        await _one.OnTheTickAsync(() => copy.Closing = true);
        await TestServer.WaitUntilAsync(async () => await _two.ReadAsync(() =>
            _two.Services.GetRequiredService<DungeonManager>().LiveElsewhere(_two.Player("Ana").Player.AccountId) == 0), "channel 2 hears that it closed", ct);
        var dungeons = _two.Services.GetRequiredService<DungeonManager>();
        var clock = _two.Services.GetRequiredService<ServerClock>();
        (await _two.ReadAsync(() => dungeons.EntryWaitSeconds(_two.Player("Ana").Player.AccountId, clock.Now))).Should().BeInRange(1, 60, "the wait began on channel 1");
        await bot.SendAsync(new ClickNpc { Vid = there.Vid }, ct);
        await bot.SyncAsync(ct);
        (await _two.ReadAsync(() => dungeons.RunningCount)).Should().Be(0);
        await _two.OnTheTickAsync(() => _two.Services.GetRequiredService<IOptions<GameOptions>>().Value.Dungeons.EntryEverySeconds = 0);
        await bot.SendAsync(new ClickNpc { Vid = there.Vid }, ct);
        await _two.FollowWarpAsync("uAna", bot, "Ana", ct);
        (await _two.ReadAsync(() => _two.Services.GetRequiredService<DungeonManager>().RunningCount)).Should().Be(1);
    }

    [Fact]
    public async Task AWaitKeptForHisNextLogin_DoesNotShortenTheOneHeBeganSinceAsync()
    {
        await EnterAsync(_one, "Ana");
        var dungeons = _one.Services.GetRequiredService<DungeonManager>();
        await _one.OnTheTickAsync(() =>
        {
            var (ana, cave) = ((PlayerEntity)_one.Player("Ana"), dungeons.Get("boss_cave")!);
            dungeons.SaveWait(ana, cave, 1000); // on the other channel
            dungeons.SaveWait(ana, cave, 970); // what this one had kept
            PrizeBook.MinutesToWait(ana.GetQuestInstance<Pallasite.Game.Quest.DungeonQuest>()!.State, "boss_cave", 60, 1010).Should().Be(50);
        });
    }

    [Fact]
    public async Task AFlagOfTheServer_IsTheSameOnBothChannelsAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (one, two) = (_one.Services.GetRequiredService<ServerFlags>(), _two.Services.GetRequiredService<ServerFlags>());
        await _one.OnTheTickAsync(() => one.Set("event_on", 5));
        await _two.WaitOnTheTickAsync(() => two.Get("event_on") == 5, "set on channel 1", ct);
        await _two.OnTheTickAsync(() => two.Add("event_on", 2));
        await _one.WaitOnTheTickAsync(() => one.Get("event_on") == 7, "added on channel 2", ct);
        await _two.OnTheTickAsync(() => two.Get("event_on").Should().Be(7, "its own message is not counted again"));
    }

    [Fact]
    public async Task AWarOnAMap_HasOneCopy_OnTheFirstChannel_AndTheOtherSaysWhereAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (ana, rui) = (await EnterAsync(_one, "Ana"), await EnterAsync(_two, "Rui"));
        foreach (var (server, name, guild) in new[] { (_one, "Ana", "Alfa"), (_two, "Rui", "Bravo") })
        {
            using (var scope = server.Services.CreateScope())
                await scope.ServiceProvider.GetRequiredService<IGuildManager>().CreateGuildAsync(guild, server.Player(name).Player.Id, ct);
            await server.OnTheTickAsync(async () => await server.Player(name).RefreshGuildAsync());
        }

        await ana.ChatAsync("/war Bravo 1", ct);
        await rui.WaitForAsync<GuildWarState>(s => s.Phase == GuildWarPhase.ReceiveDeclare, Timeout, ct);
        await rui.ChatAsync("/war Alfa", ct);
        await SaidAsync(rui, Texts.War.GroundsElsewhere, "CH1");
        await ana.WaitForAsync<GuildWarState>(s => s.Phase == GuildWarPhase.OnWar, Timeout, ct);
        await rui.WaitForAsync<GuildWarState>(s => s.Phase == GuildWarPhase.OnWar, Timeout, ct);

        (await _one.ReadAsync(() => _one.Services.GetRequiredService<GuildWarManager>().Wars.Single().Copy)).Should().NotBeNull();
        (await _two.ReadAsync(() => _two.Services.GetRequiredService<GuildWarManager>().Wars.Single().Copy)).Should().BeNull("one war, one copy");
    }
}
