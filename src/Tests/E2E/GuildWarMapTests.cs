using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Pallasite.API;
using Pallasite.API.Game.Guild;
using Pallasite.API.Game.World;
using Pallasite.API.Packets;
using Pallasite.API.Packets.Guild;
using Pallasite.API.Packets.Quest;
using Pallasite.Game;
using Pallasite.Game.Extensions;
using Pallasite.Game.GuildWars;
using Pallasite.Game.World;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>A server with a map for the arena war, where its copy and its start come after seconds and one member is enough</summary>
public sealed class GuildWarMapServer : IAsyncLifetime
{
    public const string Arena = "metin2_map_arena";

    /// <summary>A map that another process serves, and that process is not there</summary>
    public const string Elsewhere = "metin2_map_far";
    public TestServer Server { get; private set; } = null!;

    public async ValueTask InitializeAsync()
    {
        Server = new TestServer
        {
            MoreMaps = [$"{Arena} 2048000 0 4 4"],
            RemoteMaps = [Elsewhere],
            GameSettings = o =>
            {
                o.Guild.WarMinMembers = 1;
                o.Guild.WarCommandSeconds = 0;
                o.Guild.WarMapsEnabled = true;
                o.Guild.WarArenaMap = Arena;
                o.Guild.WarMapReadySeconds = 1;
                o.Guild.WarStartSeconds = 2;
            }
        };
        await Server.InitializeAsync();
    }

    public async ValueTask DisposeAsync() => await Server.DisposeAsync();
}

/// <summary>WM-1 (docs/design/guild-war-maps.md): two bots lead two guilds into an arena war</summary>
public sealed class GuildWarMapTests(GuildWarMapServer fixture) : IClassFixture<GuildWarMapServer>
{
    private static readonly TimeSpan Timeout = HeadlessClient.DefaultTimeout;
    private TestServer Server => fixture.Server;
    private GuildOptions Options => Server.Services.GetRequiredService<IOptions<GameOptions>>().Value.Guild;
    private World World => (World)Server.Services.GetRequiredService<IWorld>();

    private async Task<uint> FoundAsync(IPlayerEntity leader, string guild)
    {
        uint id;
        using (var scope = Server.Services.CreateScope())
        {
            id = (await scope.ServiceProvider.GetRequiredService<IGuildManager>().CreateGuildAsync(guild, leader.Player.Id)).Id;
        }

        await Server.OnTheTickAsync(async () => await leader.RefreshGuildAsync());
        return id;
    }

    private static Task<ChatOutcoming> SaysAsync(HeadlessClient bot, string text, CancellationToken ct) =>
        bot.WaitForAsync<ChatOutcoming>(m => m.Message == text, Timeout, ct);

    [Fact]
    public async Task Declare_Accept_TheCopyIsMadeAndTheWarStarts_OrIsCancelledWithNoMapAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (ana, _) = await Server.EnterGameAsync("arena1", "Arena1", ct);
        await using var _ = ana;
        var (cris, _) = await Server.EnterGameAsync("arena2", "Arena2", ct);
        await using var __ = cris;
        await FoundAsync(Server.Player("Arena1"), "ArenaA");
        await FoundAsync(Server.Player("Arena2"), "ArenaB");

        // with the option off the kind is refused
        Options.WarMapsEnabled = false;
        await ana.ChatAsync("/war ArenaB 1", ct);
        await SaysAsync(ana, Texts.War.TypeUnavailable.Format(Language.Pt), ct);
        Options.WarMapsEnabled = true;

        // no copy to be had: the war is cancelled and both are told
        Options.WarMapMaxCopies = 0;
        await ana.ChatAsync("/war ArenaB 1", ct);
        await cris.WaitForAsync<GuildWarState>(s => s.Phase == GuildWarPhase.ReceiveDeclare && s.Type == 1, Timeout, ct);
        await cris.ChatAsync("/war ArenaA", ct);
        var cancelled = Texts.War.MapCancelled.Format(Language.Pt, "ArenaA", "ArenaB");
        await SaysAsync(ana, cancelled, ct);
        await SaysAsync(cris, cancelled, ct);
        await ana.WaitForAsync<GuildWarState>(s => s.Phase == GuildWarPhase.End, Timeout, ct);

        // the same two may declare again at once, and this time there is a copy
        Options.WarMapMaxCopies = 16;
        await ana.ChatAsync("/war ArenaB 1", ct);
        await cris.WaitForAsync<GuildWarState>(s => s.Phase == GuildWarPhase.ReceiveDeclare, Timeout, ct);
        await cris.ChatAsync("/war ArenaA", ct);
        await SaysAsync(ana, Texts.War.Accepted.Format(Language.Pt, "ArenaA", "ArenaB", 3), ct);
        await ana.WaitForAsync<ChatOutcoming>(m => m.Message.StartsWith("O campo de guerra está pronto", StringComparison.Ordinal), Timeout, ct);
        await Server.OnTheTickAsync(() => World.Copies.Count(c => c.ForGuildWar && !c.Closing).Should().Be(1));
        await ana.WaitForAsync<GuildWarState>(s => s.Phase == GuildWarPhase.OnWar, Timeout, ct);
        await SaysAsync(cris, Texts.War.StartedMap.Format(Language.Pt, "ArenaA"), ct);

        // enemies everywhere, but a kill off the war's map is no point
        var victim = Server.Player("Arena2");
        await Server.OnTheTickAsync(() => victim.Health = 1);
        await ana.SendAsync(new Attack { Vid = victim.Vid }, ct);
        await ana.SyncAsync(ct);
        await Server.OnTheTickAsync(() => victim.Dead.Should().BeTrue());
        var point = () => ana.WaitForAsync<GuildWarPoint>(null, TimeSpan.FromSeconds(1), ct);
        await point.Should().ThrowAsync<TimeoutException>();
    }

    [Fact]
    public async Task ThePairsWait_IsTheFieldWarsAloneAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (ana, _) = await Server.EnterGameAsync("arena5", "Arena5", ct);
        await using var _ = ana;
        var (cris, _) = await Server.EnterGameAsync("arena6", "Arena6", ct);
        await using var __ = cris;
        var alpha = await FoundAsync(Server.Player("Arena5"), "ArenaE");
        var bravo = await FoundAsync(Server.Player("Arena6"), "ArenaF");
        var store = new GuildWarStore(Server.Services.GetRequiredService<IServiceScopeFactory>());

        // an arena war of the two has just ended: it makes no field declaration wait
        var now = DateTime.UtcNow;
        await store.DropAsync(await store.DeclareAsync(alpha, bravo, alpha, 1, now, now.AddMinutes(5), TimeSpan.FromMinutes(10), ct), now, ct);
        await ana.ChatAsync("/war ArenaF 0", ct);
        await cris.WaitForAsync<GuildWarState>(s => s.Phase == GuildWarPhase.ReceiveDeclare && s.Type == 0, Timeout, ct);

        // the field declaration refused: an arena one does not wait for it, the next field one does
        await cris.ChatAsync("/nowar ArenaE", ct);
        await ana.WaitForAsync<ChatOutcoming>(m => m.Message == Texts.War.Refused.Format(Language.Pt, "ArenaF") ||
                                                   m.Message == Texts.War.RefusedBy.Format(Language.Pt, "ArenaF"), Timeout, ct);
        await ana.ChatAsync("/war ArenaF 0", ct);
        await SaysAsync(ana, Texts.War.Cooldown.Format(Language.Pt, 10, "ArenaF"), ct);
        await ana.ChatAsync("/war ArenaF 1", ct);
        await cris.WaitForAsync<GuildWarState>(s => s.Phase == GuildWarPhase.ReceiveDeclare && s.Type == 1, Timeout, ct);
    }

    [Fact]
    public async Task AMemberSaysYesAndGoesIn_LogsOutToWhereHeWas_AndIsBroughtBackAtTheEndAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (ana, _) = await Server.EnterGameAsync("arena7", "Arena7", ct);
        await using var _ = ana;
        var (cris, _) = await Server.EnterGameAsync("arena8", "Arena8", ct);
        await using var __ = cris;
        var (ben, _) = await Server.EnterGameAsync("arena9", "Arena9", ct); // no guild
        await using var ___ = ben;
        await FoundAsync(Server.Player("Arena7"), "ArenaG");
        await FoundAsync(Server.Player("Arena8"), "ArenaH");
        var before = (X: 0, Y: 0);
        await Server.OnTheTickAsync(() => before = (Server.Player("Arena7").PositionX, Server.Player("Arena7").PositionY));

        await ana.ChatAsync("/war ArenaH 1", ct);
        await cris.WaitForAsync<GuildWarState>(s => s.Phase == GuildWarPhase.ReceiveDeclare, Timeout, ct);
        await cris.ChatAsync("/war ArenaG", ct);
        var line = await LineAsync(ana, ct);

        // another player is asked nothing
        var wars = Server.Services.GetRequiredService<GuildWarManager>();
        await Server.OnTheTickAsync(() => wars.Offered(Server.Player("Arena9")).Should().BeNull());

        // the line asks, and a yes goes in: at his side's place (the guild with the lower number), and the line goes
        await EnterAsync(ana, "arena7", "Arena7", line.Index, ct);
        await Server.OnTheTickAsync(() =>
        {
            var inside = Server.Player("Arena7");
            ((Map)inside.Map!).ForGuildWar.Should().BeTrue();
            (inside.PositionX - (int)inside.Map!.Position.X, inside.PositionY - (int)inside.Map.Position.Y).Should().Be((4800, 5200));
            wars.Offered(inside).Should().BeNull();
        });

        // a logout on the copy: he logs in where he said yes, and is asked again
        await ana.DisposeAsync();
        await Server.WaitForTheSessionToEndAsync("arena7", ct);
        var (again, _) = await Server.EnterGameAsync("arena7", "Arena7", ct);
        await using var ____ = again;
        await Server.OnTheTickAsync(() =>
        {
            var outside = Server.Player("Arena7");
            ((Map)outside.Map!).ForGuildWar.Should().BeFalse();
            (outside.PositionX, outside.PositionY).Should().Be(before);
        });
        line = await LineAsync(again, ct);
        await EnterAsync(again, "arena7", "Arena7", line.Index, ct);

        // the time of the war is up: everybody back, and the copy closes
        await Server.OnTheTickAsync(() => wars.Wars.Single(w => w.NameA == "ArenaG").EndsAt = DateTime.UtcNow);
        await Server.FollowWarpAsync("arena7", again, "Arena7", ct, TimeSpan.FromSeconds(30));
        await Server.OnTheTickAsync(() => (Server.Player("Arena7").PositionX, Server.Player("Arena7").PositionY).Should().Be(before));
    }

    [Fact]
    public async Task WithTheMapsProcessDown_TheWaitingWarIsCancelledByTheOthersAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (ana, _) = await Server.EnterGameAsync("arena10", "Arena10", ct);
        await using var _ = ana;
        var (cris, _) = await Server.EnterGameAsync("arena11", "Arena11", ct);
        await using var __ = cris;
        await FoundAsync(Server.Player("Arena10"), "ArenaI");
        await FoundAsync(Server.Player("Arena11"), "ArenaJ");

        Options.WarArenaMap = GuildWarMapServer.Elsewhere;
        try
        {
            await ana.ChatAsync("/war ArenaJ 1", ct);
            await cris.WaitForAsync<GuildWarState>(s => s.Phase == GuildWarPhase.ReceiveDeclare, Timeout, ct);
            await cris.ChatAsync("/war ArenaI", ct);
            var cancelled = Texts.War.MapCancelled.Format(Language.Pt, "ArenaI", "ArenaJ");
            await ana.WaitForAsync<ChatOutcoming>(m => m.Message == cancelled, TimeSpan.FromSeconds(30), ct);
        }
        finally
        {
            Options.WarArenaMap = GuildWarMapServer.Arena;
        }
    }

    private static Task<QuestInfo> LineAsync(HeadlessClient bot, CancellationToken ct) =>
        bot.WaitForAsync<QuestInfo>(q => q.Title == Texts.War.LetterTitle.Format(Language.Pt), Timeout, ct);

    private async Task EnterAsync(HeadlessClient bot, string account, string name, ushort line, CancellationToken ct)
    {
        await bot.SendAsync(new ScriptButton { Index = line }, ct);
        await bot.WaitForAsync<QuestScript>(q => q.Source.Contains("[QUESTION", StringComparison.Ordinal), Timeout, ct);
        await bot.SendAsync(new QuestAnswer { Answer = 0 }, ct);
        await Server.FollowWarpAsync(account, bot, name, ct);
    }

    [Fact]
    public async Task AMapWarFoundAtTheStart_IsCancelledAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (ana, _) = await Server.EnterGameAsync("arena3", "Arena3", ct);
        await using var _ = ana;
        var (cris, _) = await Server.EnterGameAsync("arena4", "Arena4", ct);
        await using var __ = cris;
        var alpha = await FoundAsync(Server.Player("Arena3"), "ArenaC");
        var bravo = await FoundAsync(Server.Player("Arena4"), "ArenaD");

        // the rows a server that went down left behind: a war that was running
        var store = new GuildWarStore(Server.Services.GetRequiredService<IServiceScopeFactory>());
        var now = DateTime.UtcNow;
        var id = await store.DeclareAsync(alpha, bravo, alpha, 1, now, now.AddMinutes(5), TimeSpan.Zero, ct);
        await store.AcceptAsync(id, now, now.AddHours(1), ct);
        await store.StartAsync(id, ct);
        await Server.Services.GetRequiredService<GuildWarManager>().LoadWarsAsync(ct);

        await SaysAsync(ana, Texts.War.MapCancelled.Format(Language.Pt, "ArenaC", "ArenaD"), ct);
        (await store.StateAsync(id, ct))!.Value.Status.Should().Be(Pallasite.Game.Persistence.Entities.Guilds.GuildWarStatus.Dropped);
    }
}
