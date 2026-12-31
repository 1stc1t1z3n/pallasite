using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Pallasite.API;
using Pallasite.API.Game.Types.Combat;
using Microsoft.EntityFrameworkCore;
using Pallasite.Game.Persistence;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Game.Guild;
using Pallasite.API.Game.World;
using Pallasite.API.Packets;
using Pallasite.API.Packets.Friends;
using Pallasite.API.Packets.Guild;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Packets.Party;
using Pallasite.API.Packets.PrivateShop;
using Pallasite.API.Packets.Exchange;
using Pallasite.API.Packets.Quest;
using Pallasite.Game;
using Pallasite.Game.Persistence.Entities;
using Pallasite.Game.Persistence.Entities.Guilds;
using Pallasite.Game.Extensions;
using Pallasite.Game.GuildWars;
using Pallasite.Game.Marriages;
using Pallasite.Game.World;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>A server with a map for the arena war, where its copy and its start come after seconds and one member is enough</summary>
public sealed class GuildWarMapServer : IAsyncLifetime
{
    public const string Arena = "metin2_map_arena";
    public const string FlagGround = "metin2_map_flag";

    /// <summary>A map that another process serves, and that process is not there</summary>
    public const string Elsewhere = "metin2_map_far";
    public TestServer Server { get; private set; } = null!;

    public async ValueTask InitializeAsync()
    {
        Server = Make();
        await Server.InitializeAsync();
    }

    internal static TestServer Make(Action<IServiceCollection>? replace = null) =>
        new TestServer
        {
            ReplaceServices = replace ?? (_ => { }),
            MoreMaps = [$"{Arena} 2048000 0 4 4", $"{FlagGround} 2150400 0 4 4"],
            RemoteMaps = [Elsewhere],
            Npcs = [11001, 20035, 20036, 20038], // the Battle Bailiff; the flags and their base
            GameSettings = o =>
            {
                o.Guild.WarMinMembers = 1;
                o.Guild.WarCommandSeconds = 0;
                o.Guild.WarMapsEnabled = true;
                o.Guild.WarArenaMap = Arena;
                o.Guild.WarFlagMap = FlagGround;
                o.Guild.WarMapMaxCopies = 100; // the tests of the class leave their wars running on one server: never out of war grounds
                o.Guild.WarMapReadySeconds = 1;
                o.Guild.WarStartSeconds = 2;
                (o.Death.OneIn, o.Death.MinLevel, o.Death.SharePercent) = (1, 1, 3); // every death by a monster would cost, off the war
            }
        };

    public async ValueTask DisposeAsync() => await Server.DisposeAsync();
}

/// <summary>WM-1 (docs/design/guilds/guild-war-maps.md): two bots lead two guilds into an arena war</summary>
public sealed partial class GuildWarMapTests(GuildWarMapServer fixture) : IClassFixture<GuildWarMapServer>
{
    private static readonly TimeSpan Timeout = HeadlessClient.DefaultTimeout;
    private TestServer? _own; // a test that needs data of its own starts a server of its own
    private TestServer Server => _own ?? fixture.Server;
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

    /// <summary>Out of memory and their copies closed, as at the end of a war, with nothing written. On the tick</summary>
    private void FreeWarsBut(War keep)
    {
        var wars = (List<War>)Server.Services.GetRequiredService<GuildWarManager>().Wars;
        foreach (var other in wars.Where(w => w.Id != keep.Id).ToList())
        {
            wars.Remove(other);
            other.Copy?.Closing = true;
        }
    }

    [Fact]
    public async Task AWarThatEndedWhileTheBailiffAsked_IsAnsweredAsClosedAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (ana, cris, war) = await FightAsync("Ended1", "Ended2", "EndedA", "EndedB", ct);
        await using var _ = ana;
        await using var __ = cris;
        var (ben, _) = await Server.EnterGameAsync("Ended3", "Ended3", ct);
        await using var ___ = ben;
        var wars = Server.Services.GetRequiredService<GuildWarManager>();
        var (x, y) = (0, 0);
        await Server.OnTheTickAsync(() =>
        {
            (x, y) = At((PlayerEntity)Server.Player("Ended3"));
            FreeWarsBut(war);
        });
        var bailiff = Server.SpawnMonster(11001, x + 300, y);
        await Server.WaitOnTheTickAsync(() => Server.Player("Ended3").Map?.GetEntity(bailiff.Vid) is not null, "the bailiff on the map", ct);
        await ben.SendAsync(new ClickNpc { Vid = bailiff.Vid }, ct);
        await ben.WaitForAsync<QuestScript>(s => s.Source.Contains("EndedA - EndedB", StringComparison.Ordinal), Timeout, ct);

        await Server.OnTheTickAsync(() => war.EndsAt = DateTime.UtcNow.AddSeconds(-1));
        await Server.WaitOnTheTickAsync(() => wars.Wars.All(w => w.Id != war.Id), "the war over", ct);
        await ben.AnswerQuestAsync(0, ct);

        await HearsAsync(ben, Texts.War.JoinClosed.Format(Language.Pt), ct);
        await Server.OnTheTickAsync(() => ((PlayerEntity)Server.Player("Ended3")).WarWatching.Should().BeFalse());
    }

    // more wars than one page of the bailiff's menu, on a server of its own
    [Fact]
    public async Task TheNinthWar_IsReachedByTheBailiffsMoreLineAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var own = GuildWarMapServer.Make();
        await own.InitializeAsync();
        _own = own;
        List<HeadlessClient> leaders = [];
        War ninth = null!;
        try
        {
            for (var i = 1; i <= 9; i++)
            {
                var (a, b, war) = await FightAsync($"Nine{i}a", $"Nine{i}b", $"NineA{i}", $"NineB{i}", ct);
                leaders.AddRange([a, b]);
                ninth = war;
            }

            var (ben, _) = await Server.EnterGameAsync("NineW", "NineW", ct);
            await using var __ = ben;
            var (x, y) = (0, 0);
            await Server.OnTheTickAsync(() => (x, y) = At((PlayerEntity)Server.Player("NineW")));
            var bailiff = Server.SpawnMonster(11001, x + 300, y);
            await Server.WaitOnTheTickAsync(() => Server.Player("NineW").Map?.GetEntity(bailiff.Vid) is not null, "the bailiff on the map", ct);
            await ben.SendAsync(new ClickNpc { Vid = bailiff.Vid }, ct);
            Task<QuestScript> AskedAsync(string war) => ben.WaitForAsync<QuestScript>(s => s.Source.Contains(war, StringComparison.Ordinal), Timeout, ct);
            var first = await AskedAsync("NineA1 - NineB1");
            first.Source.Should().Contain("NineA8 - NineB8").And.NotContain("NineA9");
            await ben.AnswerQuestAsync(8, ct); // "more", after the eight
            await AskedAsync("NineA9 - NineB9");
            await ben.AnswerQuestAsync(1, ct); // "more" on the last page turns back to the first
            await AskedAsync("NineA1 - NineB1");
            await ben.AnswerQuestAsync(8, ct);
            await AskedAsync("NineA9 - NineB9");
            await ben.AnswerQuestAsync(0, ct);
            await Server.FollowWarpAsync("NineW", ben, "NineW", ct);
            await Server.OnTheTickAsync(() =>
            {
                var watcher = (PlayerEntity)Server.Player("NineW");
                watcher.WarWatching.Should().BeTrue();
                At(watcher).Should().Be(((int)ninth.Copy!.Position.X + 14100, (int)ninth.Copy.Position.Y + 11700));
            });
        }
        finally
        {
            foreach (var leader in leaders) await leader.DisposeAsync();
            _own = null;
        }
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
        var cap = Options.WarMapMaxCopies;
        Options.WarMapMaxCopies = 0;
        await ana.ChatAsync("/war ArenaB 1", ct);
        await cris.WaitForAsync<GuildWarState>(s => s.Phase == GuildWarPhase.ReceiveDeclare && s.Type == 1, Timeout, ct);
        await cris.ChatAsync("/war ArenaA", ct);
        var cancelled = Texts.War.NoGround.Format(Language.Pt, "ArenaA", "ArenaB");
        await SaysAsync(ana, cancelled, ct);
        await SaysAsync(cris, cancelled, ct);
        await ana.WaitForAsync<GuildWarState>(s => s.Phase == GuildWarPhase.End, Timeout, ct);

        // the same two may declare again at once, and this time there is a copy
        Options.WarMapMaxCopies = cap;
        // the other tests of the class share the server, and their wars may still hold copies: only this war's are counted
        var others = new List<Map>();
        await Server.OnTheTickAsync(() => others = [.. World.Copies.Where(c => c.ForGuildWar)]);
        await ana.ChatAsync("/war ArenaB 1", ct);
        await cris.WaitForAsync<GuildWarState>(s => s.Phase == GuildWarPhase.ReceiveDeclare, Timeout, ct);
        await cris.ChatAsync("/war ArenaA", ct);
        await SaysAsync(ana, Texts.War.Accepted.Format(Language.Pt, "ArenaA", "ArenaB", 3), ct);
        await ana.WaitForAsync<ChatOutcoming>(m => m.Message.StartsWith("O campo de guerra está pronto", StringComparison.Ordinal), Timeout, ct);
        await Server.OnTheTickAsync(() =>
        {
            var war = Server.Services.GetRequiredService<GuildWarManager>().Wars.Single(w => w.NameA == "ArenaA");
            World.Copies.Where(c => c.ForGuildWar && !others.Contains(c)).Should().ContainSingle().Which.Should().BeSameAs(war.Copy);
        });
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
        await store.DropAsync(await store.DeclareAsync(alpha, bravo, alpha, 1, now, now.AddMinutes(5), TimeSpan.FromMinutes(10), token: ct), now, ct);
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

    /// <summary>Two guild leaders in a running arena war, both on the copy</summary>
    private async Task<(HeadlessClient Ana, HeadlessClient Cris, War War)> FightAsync(string ana, string cris, string guildA, string guildB,
        CancellationToken ct, int type = 1)
    {
        var (a, _) = await Server.EnterGameAsync(ana, ana, ct);
        var (b, _) = await Server.EnterGameAsync(cris, cris, ct);
        await FoundAsync(Server.Player(ana), guildA);
        await FoundAsync(Server.Player(cris), guildB);
        try
        {
            await a.ChatAsync($"/war {guildB} {type}", ct);
            await b.WaitForAsync<GuildWarState>(s => s.Phase == GuildWarPhase.ReceiveDeclare, Timeout, ct);
            await b.ChatAsync($"/war {guildA}", ct);
            await a.WaitForAsync<GuildWarState>(s => s.Phase == GuildWarPhase.OnWar, Timeout, ct);
            await b.WaitForAsync<GuildWarState>(s => s.Phase == GuildWarPhase.OnWar, Timeout, ct);
        }
        catch (TimeoutException e)
        {
            // a refused or cancelled war only says so in a line of chat
            throw new TimeoutException($"{e.Message}. {guildA} heard: {Said(a)}. {guildB} heard: {Said(b)}", e);
        }

        var wars = Server.Services.GetRequiredService<GuildWarManager>();
        await Server.OnTheTickAsync(() => wars.Join(Server.Player(ana)));
        await Server.FollowWarpAsync(ana, a, ana, ct);
        await Server.OnTheTickAsync(() => wars.Join(Server.Player(cris)));
        await Server.FollowWarpAsync(cris, b, cris, ct);
        War war = null!;
        await Server.OnTheTickAsync(() => war = wars.Wars.Single(w => w.NameA == guildA));
        return (a, b, war);
    }

    private static string Said(HeadlessClient bot) =>
        string.Join(" | ", bot.PacketLog.Select(x => x.Packet).OfType<ChatOutcoming>().Select(m => m.Message).TakeLast(6));

    private async Task KillAsync(HeadlessClient killer, string killerName, string victimName, CancellationToken ct)
    {
        await Server.OnTheTickAsync(() =>
        {
            var (from, to) = ((PlayerEntity)Server.Player(killerName), (PlayerEntity)Server.Player(victimName));
            from.PlaceAt(to.PositionX + 100, to.PositionY);
            to.Health = 1;
        });
        await killer.SendAsync(new Attack { Vid = Server.Player(victimName).Vid }, ct);
        await killer.SyncAsync(ct);
    }

    private static Task<ChatOutcoming> HearsAsync(HeadlessClient bot, string text, CancellationToken ct) =>
        bot.WaitForAsync<ChatOutcoming>(m => m.Message == text, TimeSpan.FromSeconds(30), ct);

    [Fact]
    public async Task TheScoreThatWins_EndsTheWarAndPaysTheLadderAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        Options.WarArenaKills = 1;
        try
        {
            var (ana, cris, war) = await FightAsync("Limit1", "Limit2", "LimitA", "LimitB", ct);
            await using var _ = ana;
            await using var __ = cris;
            await Server.OnTheTickAsync(() => war.StartsAt = DateTime.UtcNow.AddSeconds(-31));

            await KillAsync(ana, "Limit1", "Limit2", ct);
            await HearsAsync(ana, Texts.War.Won.Format(Language.Pt, ["LimitB", 1, 0, 1050]), ct);
            await HearsAsync(cris, Texts.War.Lost.Format(Language.Pt, ["LimitA", 0, 1, 930]), ct);
            await LadderAsync("LimitA", 1050, ct);
            await LadderAsync("LimitB", 930, ct);
        }
        finally
        {
            Options.WarArenaKills = 100;
        }
    }

    private async Task LadderAsync(string guild, int points, CancellationToken ct)
    {
        using var scope = Server.Services.CreateScope();
        var found = await scope.ServiceProvider.GetRequiredService<IGuildManager>().GetGuildByNameAsync(guild, ct);
        found!.LadderPoints.Should().Be(points);
    }

    [Fact]
    public async Task ASideWithNobody_IsToldAndLosesAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (ana, cris, war) = await FightAsync("Empty1", "Empty2", "EmptyA", "EmptyB", ct);
        await using var _ = ana;
        await using var __ = cris;

        // ten minutes on, the second guild's only fighter is gone
        await cris.DisposeAsync();
        await Server.WaitForTheSessionToEndAsync("Empty2", ct);
        await Server.OnTheTickAsync(() => war.StartsAt = DateTime.UtcNow.AddMinutes(-10));
        using (var limit = new CancellationTokenSource(Timeout))
        {
            while (war.NobodyB is null) await Task.Delay(50, limit.Token); // the clock looks once a second
        }

        var (back, _) = await Server.EnterGameAsync("Empty2", "Empty2", ct);
        await using var ___ = back;

        // the minute is up and nobody came
        await Server.OnTheTickAsync(() => war.NobodyB = DateTime.UtcNow);
        await HearsAsync(ana, Texts.War.Won.Format(Language.Pt, ["EmptyB", 0, 0, 1050]), ct);
        await Server.FollowWarpAsync("Empty1", ana, "Empty1", ct, TimeSpan.FromSeconds(30));
    }

    [Fact]
    public async Task AHostThatOthersEndedStops_AndAKillAfterTheEndCountsForNothingAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (ana, cris, war) = await FightAsync("Late1", "Late2", "LateA", "LateB", ct);
        await using var _ = ana;
        await using var __ = cris;

        // as the others would, when this process was not heard of
        var store = new GuildWarStore(Server.Services.GetRequiredService<IServiceScopeFactory>());
        await store.EndAsync(war.Id, 0, 0, 0, 0, 0, DateTime.UtcNow, TimeSpan.FromHours(12), outcome: 0, token: ct);
        await Server.OnTheTickAsync(() => war.LastLook = default);

        await HearsAsync(ana, Texts.War.Draw.Format(Language.Pt, "LateB", 0, 0), ct);

        // the ten seconds before everybody goes back: no score and no point
        await KillAsync(ana, "Late1", "Late2", ct);
        await Server.OnTheTickAsync(() => (war.ScoreA, war.ScoreB, war.KillsA, war.KillsB).Should().Be((0, 0, 0, 0)));
        await Server.FollowWarpAsync("Late1", ana, "Late1", ct, TimeSpan.FromSeconds(30));
    }

    [Fact]
    public async Task AHostThatOthersEndedWithAWinner_TellsWhoWonAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (ana, cris, war) = await FightAsync("Elsew1", "Elsew2", "ElsewA", "ElsewB", ct);
        await using var _ = ana;
        await using var __ = cris;

        // as the others would, the first fighter's guild having won
        var mine = Server.Player("Elsew1").Player.GuildId;
        var store = new GuildWarStore(Server.Services.GetRequiredService<IServiceScopeFactory>());
        await store.EndAsync(war.Id, war.A == mine ? 7 : 0, war.A == mine ? 0 : 7, 0, 0, 0, DateTime.UtcNow, TimeSpan.FromHours(12),
            outcome: war.A == mine ? 1 : -1, token: ct);
        await Server.OnTheTickAsync(() => war.LastLook = default);

        // the start of the line: what follows the score is the ladder's
        await ana.WaitForAsync<ChatOutcoming>(m => m.Message.StartsWith("A tua Guild ganhou a guerra contra ElsewB: 7 a 0.", StringComparison.Ordinal), Timeout, ct);
    }

    [Fact]
    public async Task TheWayIn_IsRefused_AndACancelTakesWhoIsInsideBackAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (ana, _) = await Server.EnterGameAsync("No1", "No1", ct);
        await using var _ = ana;
        var (cris, _) = await Server.EnterGameAsync("No2", "No2", ct);
        await using var __ = cris;
        var (ben, _) = await Server.EnterGameAsync("No3", "No3", ct);
        await using var ___ = ben;
        await FoundAsync(Server.Player("No1"), "NoA");
        var bravo = await FoundAsync(Server.Player("No2"), "NoB");
        await ana.ChatAsync("/war NoB 1", ct);
        await cris.WaitForAsync<GuildWarState>(s => s.Phase == GuildWarPhase.ReceiveDeclare, Timeout, ct);
        await cris.ChatAsync("/war NoA", ct);
        await ana.WaitForAsync<GuildWarState>(s => s.Phase == GuildWarPhase.OnWar, Timeout, ct);
        var wars = Server.Services.GetRequiredService<GuildWarManager>();
        var player = (PlayerEntity)Server.Player("No1");
        async Task RefusedAsync(Pallasite.API.Text text, params object[] args)
        {
            await Server.OnTheTickAsync(() => wars.Join(player));
            await HearsAsync(ana, args.Length == 0 ? text.Format(Language.Pt) : text.Format(Language.Pt, args[0]), ct);
            await Server.OnTheTickAsync(() => player.CopyPlace.Should().BeNull());
        }

        await ana.SendAsync(new ExchangeRequest { Action = ExchangeAction.Start, Arg1 = Server.Player("No3").Vid }, ct);
        await ana.SyncAsync(ct);
        await RefusedAsync(Texts.Refusal.Trade);
        await ana.SendAsync(new ExchangeRequest { Action = ExchangeAction.Cancel }, ct);
        await ana.SyncAsync(ct);

        await Server.OnTheTickAsync(() =>
        {
            player.Duels.Request(player, Server.Player("No3"));
            player.Duels.Request(Server.Player("No3"), player);
        });
        await RefusedAsync(Texts.Refusal.Duel);
        await Server.OnTheTickAsync(() => player.Duels.Leave(player));

        var guild = player.Player.GuildId;
        await Server.OnTheTickAsync(() => player.Player.GuildId = null); // left meanwhile
        await RefusedAsync(Texts.War.JoinClosed);
        await Server.OnTheTickAsync(() => player.Player.GuildId = guild);

        await Server.OnTheTickAsync(player.NoteFight);
        await Server.OnTheTickAsync(() => wars.Join(player));
        await ana.WaitForAsync<ChatOutcoming>(m => m.Message.StartsWith("Não podes viajar em combate", StringComparison.Ordinal), Timeout, ct);
        await Server.OnTheTickAsync(() => player.CopyPlace.Should().BeNull());

        // a dead player: cris
        var dead = (PlayerEntity)Server.Player("No2");
        await Server.OnTheTickAsync(() =>
        {
            dead.Die();
            wars.Join(dead);
        });
        await HearsAsync(cris, Texts.Refusal.Dead.Format(Language.Pt), ct);

        // in at last (a fight this long ago no longer counts), and a second yes is nothing
        var seconds = Server.Services.GetRequiredService<IOptions<GameOptions>>().Value.Portals;
        var fight = seconds.FightSeconds;
        seconds.FightSeconds = 0;
        try
        {
            await Server.OnTheTickAsync(() =>
            {
                wars.Join(player);
                wars.Join(player);
            });
        }
        finally
        {
            seconds.FightSeconds = fight;
        }

        await HearsAsync(ana, Texts.War.JoinClosed.Format(Language.Pt), ct);
        await Server.FollowWarpAsync("No1", ana, "No1", ct);

        // a cancel with a member inside: the other guild is gone, and he goes back
        await Server.OnTheTickAsync(() => wars.GuildGone(bravo, "NoB"));
        await Server.FollowWarpAsync("No1", ana, "No1", ct);
        await Server.OnTheTickAsync(() => ((Map)Server.Player("No1").Map!).ForGuildWar.Should().BeFalse());
    }

    private static (int X, int Y) At(PlayerEntity player) => (player.PositionX, player.PositionY);

    [Fact]
    public async Task AFallenFighter_StandsUpAtOnceOrAtHisSide_WithNoLoss_AndAfterThreeMinutesIsOutAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (ana, cris, war) = await FightAsync("Fall1", "Fall2", "FallA", "FallB", ct);
        await using var _ = ana;
        await using var __ = cris;
        var fallen = (PlayerEntity)Server.Player("Fall2");
        var side = At(fallen);
        var (experience, items) = (0u, 0);
        await Server.OnTheTickAsync(() => (experience, items) = (fallen.GetPoint(EPoint.EXPERIENCE), fallen.Inventory.Items.Count));

        // here, at once: whole and protected for a moment
        await KillAsync(ana, "Fall1", "Fall2", ct);
        await cris.ChatAsync("/restart_here", ct);
        await cris.SyncAsync(ct);
        await Server.OnTheTickAsync(() =>
        {
            (fallen.Dead, fallen.Health, fallen.ReviveProtected).Should().Be((false, (long)fallen.GetPoint(EPoint.MAX_HP), true));
            fallen.PlaceAt(side.X + 500, side.Y);
        });

        // the town: his side's place, after 7 s
        await KillAsync(ana, "Fall1", "Fall2", ct);
        await cris.ChatAsync("/restart_town", ct);
        await cris.SyncAsync(ct);
        await Server.OnTheTickAsync(() =>
        {
            fallen.Dead.Should().BeTrue("not before 7 seconds");
            fallen.DiedAt -= TimeSpan.FromSeconds(7);
        });
        await cris.ChatAsync("/restart_town", ct);
        await cris.SyncAsync(ct);
        await Server.OnTheTickAsync(() =>
        {
            (fallen.Dead, fallen.Health, fallen.OnWarCopy).Should().Be((false, (long)fallen.GetPoint(EPoint.MAX_HP), true));
            At(fallen).Should().Be(side);
            (fallen.GetPoint(EPoint.EXPERIENCE), fallen.Inventory.Items.Count).Should().Be((experience, items));
            war.ScoreA.Should().Be(2);
        });

        // nobody answers for 3 minutes: off the map, half the life, at the start of his kingdom
        await KillAsync(ana, "Fall1", "Fall2", ct);
        await Server.OnTheTickAsync(() => fallen.DiedAt -= TimeSpan.FromMinutes(3));
        await Server.FollowWarpAsync("Fall2", cris, "Fall2", ct, TimeSpan.FromSeconds(30));
        await Server.OnTheTickAsync(() =>
        {
            var out_ = (PlayerEntity)Server.Player("Fall2");
            var home = Server.Services.GetRequiredService<IOptions<GameOptions>>().Value.Empire[out_.Empire];
            At(out_).Should().Be(((int)home.X, (int)home.Y));
            (out_.Dead, out_.CopyPlace, out_.Health).Should().Be((false, null, (long)out_.GetPoint(EPoint.MAX_HP) / 2));
        });
    }

    [Fact]
    public async Task OnTheWarMap_TheRiderTheGuildEffectAndThePartyStayAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (ana, _) = await Server.EnterGameAsync("Keep1", "Keep1", ct);
        await using var _ = ana;
        var (cris, _) = await Server.EnterGameAsync("Keep2", "Keep2", ct);
        await using var __ = cris;
        await FoundAsync(Server.Player("Keep1"), "KeepA");
        await FoundAsync(Server.Player("Keep2"), "KeepB");
        await ana.SendAsync(new PartyInviteRequest { Vid = Server.Player("Keep2").Vid }, ct);
        await cris.WaitForAsync<PartyInvite>(null, Timeout, ct);
        await cris.SendAsync(new PartyInviteAnswer { LeaderVid = Server.Player("Keep1").Vid, Accept = 1 }, ct);
        await cris.SyncAsync(ct);
        await ana.ChatAsync("/war KeepB 1", ct);
        await cris.WaitForAsync<GuildWarState>(s => s.Phase == GuildWarPhase.ReceiveDeclare, Timeout, ct);
        await cris.ChatAsync("/war KeepA", ct);
        await ana.WaitForAsync<GuildWarState>(s => s.Phase == GuildWarPhase.OnWar, Timeout, ct);
        var wars = Server.Services.GetRequiredService<GuildWarManager>();
        await Server.OnTheTickAsync(() =>
        {
            var rider = (PlayerEntity)Server.Player("Keep1");
            rider.Party.Should().NotBeNull();
            rider.GiveHorse(25);
            rider.GetOnHorse(anywhere: true);
            wars.Join(rider);
        });
        await Server.FollowWarpAsync("Keep1", ana, "Keep1", ct);
        await Server.OnTheTickAsync(() => ((PlayerEntity)Server.Player("Keep1")).GiveGuildSkill(0, 5, 600));
        await Task.Delay(1500, ct); // the guild effects are looked at once a second
        await Server.OnTheTickAsync(() =>
        {
            var rider = (PlayerEntity)Server.Player("Keep1");
            rider.OnWarCopy.Should().BeTrue();
            rider.MountVnum.Should().NotBe(0u);
            rider.HasAffect(GuildSkills.FirstAffect).Should().BeTrue();
            rider.CanReceiveGuildSkill.Should().BeTrue();
        });

        await ana.SendAsync(new PartyLeave(), ct);
        await ana.SyncAsync(ct);
        await Server.OnTheTickAsync(() => Server.Player("Keep1").Party.Should().BeNull("a party is left there as outside"));
    }

    [Fact]
    public async Task WithAShopOpen_TheWayInIsRefused_AndAnUnseenStaffMemberDoesNotCountAsPresentAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var shops = Server.Services.GetRequiredService<IOptions<GameOptions>>().Value.PrivateShops;
        shops.RequiredItem = 0;
        var (ana, cris, war) = await FightAsync("Unseen1", "Unseen2", "UnseenA", "UnseenB", ct);
        await using var _ = ana;
        await using var __ = cris;
        var (ben, _) = await Server.EnterGameAsync("Unseen3", "Unseen3", ct);
        await using var ___ = ben;
        var seller = (PlayerEntity)Server.Player("Unseen3");
        uint guild = 0;
        await Server.OnTheTickAsync(() => guild = ((PlayerEntity)Server.Player("Unseen1")).Player.GuildId!.Value);
        var sword = await Server.GiveItemAsync(seller, TestServer.Sword);
        await ben.SendAsync(new MyShopBuild
        {
            Sign = "Loja", Items = [new MyShopItem { ItemId = sword.ItemId, Count = 1, Window = sword.Window, Position = (ushort)sword.Position, Price = 300, DisplayPosition = 0 }]
        }, ct);
        await ben.WaitForAsync<ShopSign>(x => x.Vid == seller.Vid, Timeout, ct);
        await Server.OnTheTickAsync(() =>
        {
            seller.Player.GuildId = guild; // a member of a guild at war
            var wars = Server.Services.GetRequiredService<GuildWarManager>();
            wars.Join(seller);
            seller.CopyPlace.Should().BeNull();
            seller.Player.GuildId = null;
        });
        await HearsAsync(ben, Texts.Refusal.Window.Format(Language.Pt), ct);

        await Server.OnTheTickAsync(() =>
        {
            war.StartsAt = DateTime.UtcNow.AddMinutes(-10);
            ((PlayerEntity)Server.Player("Unseen2")).Die();
        });
        await Task.Delay(1500, ct);
        await Server.OnTheTickAsync(() =>
        {
            war.NobodyB.Should().BeNull("the fallen are there until they are taken out");
            // the staff's own switch refuses one whose guild is at war: he stands up and is out of the guild for the moment he uses it
            var staff = (PlayerEntity)Server.Player("Unseen2");
            staff.Revive(town: false);
            var own = staff.Player.GuildId;
            staff.Player.GuildId = null;
            staff.ToggleWatching().Should().NotBeNull();
            staff.Player.GuildId = own;
        });
        using (var limit = new CancellationTokenSource(Timeout))
        {
            while (war.NobodyB is null) await Task.Delay(50, limit.Token);
        }

        await Server.OnTheTickAsync(() =>
        {
            war.NobodyA.Should().BeNull();
        });
    }

    [Fact]
    public async Task OneWhoLogsOutDead_ComesBackWhereHeWasBefore_AliveAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (ana, cris, war) = await FightAsync("Gone1", "Gone2", "GoneA", "GoneB", ct);
        await using var _ = ana;
        await using var __ = cris;
        var exit = (0, 0);
        await Server.OnTheTickAsync(() => exit = ((PlayerEntity)Server.Player("Gone2")).CopyPlace!.Exit);
        await KillAsync(ana, "Gone1", "Gone2", ct);

        await cris.DisposeAsync();
        await Server.WaitForTheSessionToEndAsync("Gone2", ct);
        var (back, _) = await Server.EnterGameAsync("Gone2", "Gone2", ct);
        await using var ___ = back;

        await Server.OnTheTickAsync(() =>
        {
            var again = (PlayerEntity)Server.Player("Gone2");
            At(again).Should().Be(exit);
            (again.Dead, again.CopyPlace).Should().Be((false, null));
            again.Health.Should().Be(again.GetPoint(EPoint.MAX_HP), "saved at his leaving with what the war's town choice gives");
        });
    }

    [Fact]
    public async Task ARestartAskedOnTheWayOut_IsNotOneOfTheCopyAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (ana, cris, war) = await FightAsync("Late3", "Late4", "LateC", "LateD", ct);
        await using var _ = ana;
        await using var __ = cris;
        await KillAsync(ana, "Late3", "Late4", ct);

        await Server.OnTheTickAsync(() =>
        {
            var fallen = (PlayerEntity)Server.Player("Late4");
            var fell = At(fallen);
            fallen.Restart.Town.Should().NotBeNull("the war's side place, while he is there");

            fallen.LeaveToExit(); // what the closing of the copy does with him

            fallen.Restart.Should().Be(fallen.StandardRestart);
            fallen.DiedAt -= TimeSpan.FromMinutes(1);
            fallen.Respawn(town: true); // asked before the client has followed the warp
            At(fallen).Should().Be(fell, "he is on his way out and goes nowhere else");
        });
    }

    [Fact]
    public async Task KilledByAMonsterOnTheWarMap_AndWarpedOutDead_LosesNothingAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (ana, cris, _) = await FightAsync("Free1", "Free2", "FreeA", "FreeB", ct);
        await using var _a = ana;
        await using var _c = cris;
        var player = (PlayerEntity)Server.Player("Free2");
        var dog = Server.SpawnMonster(TestServer.WildDog, TestServer.StartX, TestServer.StartY); // only the hand that strikes: it need not be near
        await Server.OnTheTickAsync(() =>
        {
            player.Player.Level = 4;
            player.Player.Experience = 1_000;
            player.Damage(dog, EDamageType.NORMAL, 1_000_000);
            player.Dead.Should().BeTrue();
            player.LeaveToExit(); // out, still dead
        });

        await Server.FollowWarpAsync("Free2", cris, "Free2", ct);

        await Server.OnTheTickAsync(() => Server.Player("Free2").GetPoint(EPoint.EXPERIENCE).Should().Be(1_000u));
    }

    [Fact]
    public async Task OneWhoIsDead_GetsNoWayIn_AndOneWhoDiesOnTheWayInOrOut_ArrivesAliveAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (ana, cris, war) = await FightAsync("Fell1", "Fell2", "FellA", "FellB", ct);
        await using var _ = ana;
        await using var __ = cris;
        var wars = Server.Services.GetRequiredService<GuildWarManager>();
        await Server.OnTheTickAsync(() => ((PlayerEntity)Server.Player("Fell2")).LeaveToExit());
        await Server.FollowWarpAsync("Fell2", cris, "Fell2", ct);

        await Server.OnTheTickAsync(() =>
        {
            var player = (PlayerEntity)Server.Player("Fell2");
            player.Die();
            wars.Join(player);
            (player.Dead, player.CopyPlace).Should().Be((true, null), "the dead start no warp to the war");
        });
        await HearsAsync(cris, Texts.Refusal.Dead.Format(Language.Pt), ct);

        // the last blow lands when the way in has begun
        await Server.OnTheTickAsync(() =>
        {
            var player = (PlayerEntity)Server.Player("Fell2");
            player.Revive(town: false);
            wars.Join(player);
            player.Die();
        });
        await Server.FollowWarpAsync("Fell2", cris, "Fell2", ct);
        await Server.OnTheTickAsync(() =>
        {
            var player = (PlayerEntity)Server.Player("Fell2");
            (player.Dead, player.OnWarCopy).Should().Be((false, true));
            player.Health.Should().BeGreaterThan(0);
        });

        // dead when the end of the war takes him out
        var exit = (0, 0);
        await Server.OnTheTickAsync(() =>
        {
            var player = (PlayerEntity)Server.Player("Fell2");
            exit = player.CopyPlace!.Exit;
            player.Die();
            war.EndsAt = DateTime.UtcNow;
        });
        await Server.FollowWarpAsync("Fell2", cris, "Fell2", ct, TimeSpan.FromSeconds(30));
        await Server.OnTheTickAsync(() =>
        {
            var player = (PlayerEntity)Server.Player("Fell2");
            (player.Dead, player.CopyPlace).Should().Be((false, null));
            At(player).Should().Be(exit);
            player.Health.Should().BeGreaterThan(0);
        });
    }

    [Fact]
    public async Task TheNumbersOnTheMap_AreSaidAtEachEntry_AndNotWhenNoneChangedAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (ana, cris, war) = await FightAsync("Count1", "Count2", "CountA", "CountB", ct);
        await using var _ = ana;
        await using var __ = cris;
        var a = war.A; // CountA, founded first
        var two = $"WarUC {a} 1 {war.B} 1 0";

        // the second to come in made the number change: both are told
        await HearsAsync(cris, "ObserverCount 0", ct);
        await HearsAsync(cris, two, ct);
        await HearsAsync(ana, $"WarUC {a} 1 {war.B} 0 0", ct);
        await HearsAsync(ana, two, ct);

        // one leaves and comes back: he is told, and nothing changed for the other
        await cris.DisposeAsync();
        await Server.WaitForTheSessionToEndAsync("Count2", ct);
        var (back, _) = await Server.EnterGameAsync("Count2", "Count2", ct);
        await using var ___ = back;
        var wars = Server.Services.GetRequiredService<GuildWarManager>();
        var more = () => ana.WaitForAsync<ChatOutcoming>(m => m.Message.StartsWith("WarUC ", StringComparison.Ordinal), TimeSpan.FromSeconds(2), ct);
        await Server.OnTheTickAsync(() => wars.Join(Server.Player("Count2")));
        await Server.FollowWarpAsync("Count2", back, "Count2", ct);
        await HearsAsync(back, two, ct);
        await more.Should().ThrowAsync<TimeoutException>();
    }

    [Fact]
    public async Task AHiddenStaffMember_IsNotMadeAWarsWatcherAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (ana, cris, war) = await FightAsync("Hid1", "Hid2", "HidA", "HidB", ct);
        await using var _ = ana;
        await using var __ = cris;
        var (ben, _) = await Server.EnterGameAsync("Hid3", "Hid3", ct);
        await using var ___ = ben;

        await Server.OnTheTickAsync(() =>
        {
            var staff = (PlayerEntity)Server.Player("Hid3");
            staff.ToggleWatching();

            // the Bailiff's answer, had it got this far: refused
            staff.Services.GetRequiredService<GuildWarManager>().Watch(staff, war.Id);
            (staff.WarpTo, staff.StaffWatching).Should().Be((null, true));

            staff.ArriveToWatchWar();
            (staff.StaffWatching, staff.WarWatching).Should().Be((true, false));
        });
    }

    [Fact]
    public async Task AWatcher_SeesTheWarUnseen_TakesNoPart_AndGoesBackWhereHeAskedAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (ana, cris, war) = await FightAsync("Watch1", "Watch2", "WatchA", "WatchB", ct);
        await using var _ = ana;
        await using var __ = cris;
        var (ben, _) = await Server.EnterGameAsync("Watch3", "Watch3", ct);
        await using var ___ = ben;
        var wars = Server.Services.GetRequiredService<GuildWarManager>();
        var (x, y) = (0, 0);
        await Server.OnTheTickAsync(() =>
        {
            (x, y) = At((PlayerEntity)Server.Player("Watch3"));
            FreeWarsBut(war); // the tests before this one leave theirs open: only this one is listed
        });
        var bailiff = Server.SpawnMonster(11001, x + 300, y);
        await Server.WaitOnTheTickAsync(() => Server.Player("Watch3").Map?.GetEntity(bailiff.Vid) is not null, "the bailiff on the map", ct);
        Task AskAsync() => ben.SendAsync(new ClickNpc { Vid = bailiff.Vid }, ct);
        async Task AnswerAsync()
        {
            await ben.WaitForAsync<QuestScript>(s => s.Source.Contains(Texts.War.WatchQuestion.Format(Language.Pt), StringComparison.Ordinal), Timeout, ct);
            await ben.AnswerQuestAsync(0, ct); // the only war listed
        }

        // no room: said, and he stays
        Options.WarMaxWatchers = 0;
        try
        {
            await AskAsync();
            await AnswerAsync();
            await HearsAsync(ben, Texts.War.WatchFull.Format(Language.Pt), ct);
        }
        finally
        {
            Options.WarMaxWatchers = 100;
        }

        await AskAsync();
        await AnswerAsync();
        await Server.FollowWarpAsync("Watch3", ben, "Watch3", ct);

        // told as a watcher, counted as one and as no side's; the fighters hear the number
        var one = $"WarUC {war.A} 1 {war.B} 1 1";
        await ben.WaitForAsync<GuildWarState>(s => s.Guild == war.A && s.Enemy == war.B && s.Phase == GuildWarPhase.OnWar, Timeout, ct);
        await HearsAsync(ben, one, ct);
        await HearsAsync(ana, "ObserverCount 1", ct);
        await HearsAsync(ana, one, ct);

        // his client is told once that it watches, before the state; a fighter's never
        static bool Mode(object packet) => packet is ChatOutcoming { MessageType: Pallasite.API.Game.Types.ChatMessageType.COMMAND } line &&
                                                        line.Message.StartsWith("ObserverMode", StringComparison.Ordinal);
        await ben.SyncAsync(ct);
        var told = ben.PacketLog.Where(e => !e.Sent).Select(e => e.Packet).ToList();
        told.Where(Mode).Should().ContainSingle().Which.Should().BeOfType<ChatOutcoming>().Which.Message.Should().Be("ObserverMode 1");
        told.FindIndex(Mode).Should().BeLessThan(told.FindIndex(p => p is GuildWarState { Phase: GuildWarPhase.OnWar }));

        // nobody sees him, nobody hurts him, and his own blow is refused
        var life = 0L;
        await Server.OnTheTickAsync(() =>
        {
            var (watcher, fighter) = ((PlayerEntity)Server.Player("Watch3"), (PlayerEntity)Server.Player("Watch1"));
            (watcher.WarWatching, watcher.OnWarCopy).Should().Be((true, true));
            At(watcher).Should().Be(((int)war.Copy!.Position.X + 14100, (int)war.Copy.Position.Y + 11700));
            watcher.IsHiddenFrom(fighter).Should().BeTrue();
            fighter.PlaceAt(watcher.PositionX + 100, watcher.PositionY);
            watcher.Damage(fighter, EDamageType.NORMAL, 50).Should().Be(-1);
            life = fighter.Health;
        });
        await ben.SendAsync(new Attack { Vid = Server.Player("Watch1").Vid }, ct);
        await HearsAsync(ben, Texts.War.Watching.Format(Language.Pt), ct);
        await Server.OnTheTickAsync(() => Server.Player("Watch1").Health.Should().Be(life));

        // his line is for the watchers; no whisper to who fights
        await ben.ChatAsync("boa guerra", ct);
        await ben.WaitForAsync<ChatOutcoming>(m => m.Message == "Watch3 : boa guerra", Timeout, ct);
        await ben.SendAsync(new WhisperIncoming { NameTo = "Watch1", Message = "psst" }, ct);
        await HearsAsync(ben, Texts.War.Watching.Format(Language.Pt), ct);
        var leaked = () => ana.WaitForAsync<ChatOutcoming>(m => m.Message.Contains("boa guerra", StringComparison.Ordinal), TimeSpan.FromSeconds(1), ct);
        await leaked.Should().ThrowAsync<TimeoutException>();
        var whispered = () => ana.WaitForAsync<WhisperOutcoming>(null, TimeSpan.FromSeconds(1), ct);
        await whispered.Should().ThrowAsync<TimeoutException>();

        // he sees the fight
        await KillAsync(ana, "Watch1", "Watch2", ct);
        await ben.WaitForAsync<GuildWarPoint>(p => p.Gaining == war.A && p.Points == 1, Timeout, ct);

        // a hidden member of the staff on the map is no watcher in any number
        await Server.OnTheTickAsync(() =>
        {
            var staff = (PlayerEntity)Server.Player("Watch2");
            staff.Revive(town: false);
            var own = staff.Player.GuildId;
            staff.Player.GuildId = null; // the staff switch refuses one whose guild is at war
            staff.ToggleWatching().Should().NotBeNull();
            staff.Player.GuildId = own;
        });
        await ben.ChatAsync("/war_leave", ct);
        await Server.FollowWarpAsync("Watch3", ben, "Watch3", ct);
        await HearsAsync(ana, "ObserverCount 0", ct);

        // neither the fighter nor the staff member who watched was ever told so
        await ana.SyncAsync(ct);
        ana.PacketLog.Where(e => !e.Sent).Select(e => (object)e.Packet).Where(Mode).Should().BeEmpty();
        cris.PacketLog.Where(e => !e.Sent).Select(e => (object)e.Packet).Where(Mode).Should().BeEmpty();
        await Server.OnTheTickAsync(() =>
        {
            var back = (PlayerEntity)Server.Player("Watch3");
            (back.WarWatching, back.Invisible, back.CopyPlace).Should().Be((false, false, null));
            At(back).Should().Be((x, y));
        });
    }

    /// <summary>Asks to watch (the Bailiff's click has its own test) and follows the warp; where he asked</summary>
    private async Task<(int X, int Y)> WatchAsync(HeadlessClient bot, string name, War war, CancellationToken ct)
    {
        var from = (0, 0);
        var wars = Server.Services.GetRequiredService<GuildWarManager>();
        await Server.OnTheTickAsync(() =>
        {
            var player = (PlayerEntity)Server.Player(name);
            from = At(player);
            wars.Watch(player, war.Id);
        });
        await Server.FollowWarpAsync(name, bot, name, ct);
        await Server.OnTheTickAsync(() => ((PlayerEntity)Server.Player(name)).WarWatching.Should().BeTrue());
        return from;
    }

    /// <summary>Out of the war's map as he asked: seen again, and no part of the watching left on him. On the tick</summary>
    private void IsBack(string name, (int X, int Y) from, string seenBy)
    {
        var back = (PlayerEntity)Server.Player(name);
        (back.WarWatching, back.Invisible, back.Hidden, back.CopyPlace).Should().Be((false, false, false, null));
        At(back).Should().Be(from);
        back.IsHiddenFrom(Server.Player(seenBy)).Should().BeFalse();
        back.WhyNot(Activity.Trade).Should().BeNull();
    }

    [Fact]
    public async Task TheClientsExitButton_TakesAWatcherBackAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (ana, cris, war) = await FightAsync("Exit1", "Exit2", "ExitA", "ExitB", ct);
        await using var _ = ana;
        await using var __ = cris;
        var (ben, _) = await Server.EnterGameAsync("Exit3", "Exit3", ct);
        await using var ___ = ben;
        var from = await WatchAsync(ben, "Exit3", war, ct);

        await ben.ChatAsync("/observer_exit", ct);
        await Server.FollowWarpAsync("Exit3", ben, "Exit3", ct);
        await Server.OnTheTickAsync(() => IsBack("Exit3", from, "Exit1"));
    }

    [Fact]
    public async Task TwoWatchers_HearEachOther_AndTheEndOfTheWarSendsThemBackAsTheyWereAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (ana, cris, war) = await FightAsync("Pair1", "Pair2", "PairA", "PairB", ct);
        await using var _ = ana;
        await using var __ = cris;
        var (ben, _) = await Server.EnterGameAsync("Pair3", "Pair3", ct);
        await using var ___ = ben;
        var (dan, _) = await Server.EnterGameAsync("Pair4", "Pair4", ct);
        await using var ____ = dan;
        var had = (0L, 0u);
        await Server.OnTheTickAsync(() => had = (Server.Player("Pair3").Health, Server.Player("Pair3").Player.Experience));
        var bens = await WatchAsync(ben, "Pair3", war, ct);
        var dans = await WatchAsync(dan, "Pair4", war, ct);
        await HearsAsync(ben, "ObserverCount 2", ct);

        // a line and a shout are for those who watch, and nobody else
        await ben.ChatAsync("ola", ct);
        await dan.WaitForAsync<ChatOutcoming>(m => m.MessageType == Pallasite.API.Game.Types.ChatMessageType.NORMAL && m.Message == "Pair3 : ola", Timeout, ct);
        await dan.SendAsync(new ChatIncoming { MessageType = Pallasite.API.Game.Types.ChatMessageType.SHOUT, Message = "viva" }, ct);
        await ben.WaitForAsync<ChatOutcoming>(m => m.MessageType == Pallasite.API.Game.Types.ChatMessageType.SHOUT && m.Message == "Pair4 : viva", Timeout, ct);
        var leaked = () => ana.WaitForAsync<ChatOutcoming>(m => m.Message is "Pair3 : ola" or "Pair4 : viva", TimeSpan.FromSeconds(1), ct);
        await leaked.Should().ThrowAsync<TimeoutException>();

        await Server.OnTheTickAsync(() => war.EndsAt = DateTime.UtcNow);
        await ben.WaitForAsync<GuildWarState>(s => s.Phase == GuildWarPhase.End, Timeout, ct);
        await Server.FollowWarpAsync("Pair3", ben, "Pair3", ct, TimeSpan.FromSeconds(30));
        await Server.FollowWarpAsync("Pair4", dan, "Pair4", ct, TimeSpan.FromSeconds(30));
        await Server.OnTheTickAsync(() =>
        {
            IsBack("Pair3", bens, "Pair4");
            IsBack("Pair4", dans, "Pair3");
            (Server.Player("Pair3").Health, Server.Player("Pair3").Player.Experience).Should().Be(had);
            (war.ScoreA, war.ScoreB).Should().Be((0, 0));
        });
    }

    [Fact]
    public async Task OneWhoLogsOutWatching_LogsInWhereHeAsked_SeenAndFreeAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (ana, cris, war) = await FightAsync("Quit1", "Quit2", "QuitA", "QuitB", ct);
        await using var _ = ana;
        await using var __ = cris;
        var (ben, _) = await Server.EnterGameAsync("Quit3", "Quit3", ct);
        var from = await WatchAsync(ben, "Quit3", war, ct);
        await HearsAsync(ana, "ObserverCount 1", ct);

        await ben.DisposeAsync();
        await Server.WaitForTheSessionToEndAsync("Quit3", ct);
        await HearsAsync(ana, "ObserverCount 0", ct);

        var (back, _) = await Server.EnterGameAsync("Quit3", "Quit3", ct);
        await using var ___ = back;
        await Server.OnTheTickAsync(() => IsBack("Quit3", from, "Quit1"));
        await back.ChatAsync("voltei", ct);
        await back.WaitForAsync<ChatOutcoming>(m => m.Message == "Quit3 : voltei", Timeout, ct);
    }

    [Fact]
    public async Task TheStaff_SeeWhoWatches_ButNotTheNameOfOneAboveThemAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (ana, cris, war) = await FightAsync("Gm1", "Gm2", "GmA", "GmB", ct);
        await using var _ = ana;
        await using var __ = cris;
        var (plain, _) = await Server.EnterGameAsync("Gm3", "Gm3", ct);
        await using var ___ = plain;
        var (boss, _) = await Server.EnterGameAsync("Gm4", "Gm4", ct);
        await using var ____ = boss;
        var (helper, _) = await Server.EnterGameAsync("Gm5", "Gm5", ct);
        await using var _____ = helper;
        var helpers = Guid.NewGuid();
        using (var scope = Server.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
            db.PermissionGroups.Add(new PermGroup { Id = helpers, Name = "Watchers", Permissions = [new PermAuth { Id = Guid.NewGuid(), GroupId = helpers, Command = "war_watchers" }] });
            await db.SaveChangesAsync(ct);
        }

        await Server.Services.GetRequiredService<ICommandManager>().ReloadAsync(ct);
        await WatchAsync(plain, "Gm3", war, ct);
        await WatchAsync(boss, "Gm4", war, ct);
        await Server.OnTheTickAsync(() => Server.Player("Gm4").Groups.Add(PermGroup.OperatorGroup)); // after the warp, which reads him anew
        await Server.OnTheTickAsync(() => Server.Player("Gm5").Groups.Add(helpers));

        // from outside, by the name of either guild: a rank below the operator counts him and does not name him
        await helper.ChatAsync("/war_watchers gmb", ct);
        await HearsAsync(helper, Texts.War.WatchersOf.Format(Language.Pt, "GmA", "GmB", 2), ct);
        await HearsAsync(helper, Texts.War.WatcherLine.Format(Language.Pt, "Gm3", Server.Player("Gm3").Player.Level), ct);
        await helper.SyncAsync(ct);
        helper.PacketLog.Should().NotContain(e => e.Packet is ChatOutcoming && ((ChatOutcoming)e.Packet).Message.StartsWith("Gm4", StringComparison.Ordinal));

        // a guild named and no war of it found here: a line of its own
        await helper.ChatAsync("/war_watchers Nobody", ct);
        await HearsAsync(helper, Texts.War.NoMapWarOfGuild.Format(Language.Pt, "Nobody"), ct);

        // no war where he stands
        await helper.ChatAsync("/war_watchers", ct);
        await HearsAsync(helper, Texts.War.NoWarToLookAt.Format(Language.Pt), ct);

        // on the war's map, and of the operators: both
        await Server.OnTheTickAsync(() => Server.Player("Gm1").Groups.Add(PermGroup.OperatorGroup));
        await ana.ChatAsync("/war_watchers", ct);
        await HearsAsync(ana, Texts.War.WatcherLine.Format(Language.Pt, "Gm3", Server.Player("Gm3").Player.Level), ct);
        await HearsAsync(ana, Texts.War.WatcherLine.Format(Language.Pt, "Gm4", Server.Player("Gm4").Player.Level), ct);

        // without the permission: refused, and nothing of it is told
        await cris.ChatAsync("/war_watchers GmA", ct);
        await HearsAsync(cris, Pallasite.Game.Commands.CommandTexts.NoPermission.Format(Language.Pt), ct);
        await cris.SyncAsync(ct);
        cris.PacketLog.Should().NotContain(e => e.Packet is ChatOutcoming && ((ChatOutcoming)e.Packet).Message == Texts.War.WatchersOf.Format(Language.Pt, "GmA", "GmB", 2));

        // the war is over and its map closing, the watchers still on it: it is no war to look at any more
        await Server.OnTheTickAsync(() => war.EndsAt = DateTime.UtcNow.AddSeconds(-1));
        var wars = Server.Services.GetRequiredService<GuildWarManager>();
        await Server.WaitOnTheTickAsync(() => wars.Wars.All(w => w.Id != war.Id), "the war over", ct);
        await helper.ChatAsync("/war_watchers GmB", ct);
        await HearsAsync(helper, Texts.War.NoMapWarOfGuild.Format(Language.Pt, "GmB"), ct);
        await ana.ChatAsync("/war_watchers", ct);
        await HearsAsync(ana, Texts.War.NoWarToLookAt.Format(Language.Pt), ct);
    }

    [Fact]
    public async Task AMemberOfASide_MayWatch_AndKeepsNoEmptySideAliveAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (ana, cris, war) = await FightAsync("Side1", "Side2", "SideA", "SideB", ct);
        await using var _ = ana;
        await using var __ = cris;
        await Server.OnTheTickAsync(() => ((PlayerEntity)Server.Player("Side2")).LeaveToExit());
        await Server.FollowWarpAsync("Side2", cris, "Side2", ct);
        // another of his side is there to be beaten, and leaves afterwards
        var (ben, _) = await Server.EnterGameAsync("Side3", "Side3", ct);
        await using var ___ = ben;
        await MoveToAsync(Server.Player("Side3").Player.Id, from: null, war.B, ct);
        await Server.OnTheTickAsync(() =>
        {
            ((PlayerEntity)Server.Player("Side3")).Player.GuildId = war.B;
            Server.Services.GetRequiredService<GuildWarManager>().Join(Server.Player("Side3"));
        });
        await Server.FollowWarpAsync("Side3", ben, "Side3", ct);

        await cris.SyncAsync(ct);
        var before = cris.PacketLog.Count;
        IEnumerable<T> Got<T>() => cris.PacketLog.Skip(before).Where(e => !e.Sent).Select(e => e.Packet).OfType<T>();
        var from = await WatchAsync(cris, "Side2", war, ct);
        // still counted as one of his side who took part, and now a watcher besides
        await HearsAsync(cris, $"WarUC {war.A} 1 {war.B} 2 1", ct);
        await cris.SyncAsync(ct);
        Got<GuildWarState>().Should().ContainSingle().Which.Guild.Should().Be(war.B);
        Got<GuildWarPoint>().Select(p => p.Gaining).Should().BeEquivalentTo([war.A, war.B]);

        before = cris.PacketLog.Count;
        await KillAsync(ana, "Side1", "Side3", ct);
        await cris.WaitForAsync<GuildWarPoint>(p => p.Gaining == war.A && p.Points > 0, Timeout, ct);
        await cris.SyncAsync(ct);
        Got<GuildWarPoint>().Should().ContainSingle();
        await ben.DisposeAsync(); // nobody of his side is left but the watcher
        await Server.WaitForTheSessionToEndAsync("Side3", ct);

        await Server.OnTheTickAsync(() => war.StartsAt = DateTime.UtcNow.AddMinutes(-10));
        await HearsAsync(cris, Texts.War.NobodyThere.Format(Language.Pt), ct);
        await Server.OnTheTickAsync(() => war.NobodyB = DateTime.UtcNow);
        var lost = Texts.War.Lost.Format(Language.Pt, ["SideA", 0, 0, 1000]).Split('0')[0]; // the score is the kill's
        await cris.WaitForAsync<ChatOutcoming>(m => m.Message.StartsWith(lost, StringComparison.Ordinal), Timeout, ct);
        await Server.FollowWarpAsync("Side2", cris, "Side2", ct, TimeSpan.FromSeconds(30));
        await Server.FollowWarpAsync("Side1", ana, "Side1", ct, TimeSpan.FromSeconds(30));
        await Server.OnTheTickAsync(() => IsBack("Side2", from, "Side1"));
    }

    [Fact]
    public async Task OneWhoWatches_IsStillOnlineToHisOwn_ButNoRingJoinsThem_AndHeWaitsToWatchAgainAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (ana, cris, war) = await FightAsync("Kin1", "Kin2", "KinA", "KinB", ct);
        await using var _ = ana;
        await using var __ = cris;
        var (ben, _) = await Server.EnterGameAsync("Kin3", "Kin3", ct);
        await using var ___ = ben;
        var (dan, _) = await Server.EnterGameAsync("Kin4", "Kin4", ct);
        await using var ____ = dan;
        var (pb, pd) = ((PlayerEntity)Server.Player("Kin3"), (PlayerEntity)Server.Player("Kin4"));

        // friends, both ways, and married
        await ben.SendAsync(new MessengerAddByName { Name = "Kin4" }, ct);
        await dan.WaitForAsync<ChatOutcoming>(m => m.Message.StartsWith("messenger_auth "), Timeout, ct);
        await dan.ChatAsync("/messenger_auth y Kin3", ct);
        await ben.WaitForAsync<MessengerLogin>(m => m.Name == "Kin4", Timeout, ct);
        var marriages = Server.Services.GetRequiredService<MarriageService>();
        await using (var scope = Server.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
            var row = Marriage.Engage(pb.Player.Id, pd.Player.Id, DateTime.UtcNow.AddDays(-10));
            row.State = MarriageState.Married;
            db.Marriages.Add(row);
            await db.SaveChangesAsync(ct);
        }

        await Server.OnTheTickAsync(() => marriages.EnterAsync(pb));
        await Server.OnTheTickAsync(() => marriages.EnterAsync(pd));
        await Server.WaitOnTheTickAsync(() => pb.Marriage is not null && pd.Marriage is not null, "both read the pair", ct);

        var from = await WatchAsync(dan, "Kin4", war, ct);
        var watcher = () => (PlayerEntity)Server.Player("Kin4");
        await ben.SyncAsync(ct);
        var before = ben.PacketLog.Count;
        await ben.SendAsync(new MessengerAddByName { Name = "Kin4" }, ct); // no news: already friends
        await ben.SyncAsync(ct);
        ben.PacketLog.Skip(before).Should().NotContain(e => e.Packet is MessengerLogout);
        await Server.OnTheTickAsync(() =>
        {
            marriages.OnlinePartnerOf(pb).Should().BeSameAs(watcher());
            marriages.Find("Kin4").Should().BeSameAs(watcher());
            var at = At(pb);
            pb.UseWeddingRing();
            watcher().UseWeddingRing();
            (pb.CopyPlace, At(pb), watcher().WarWatching).Should().Be((null, at, true));
        });
        await HearsAsync(ben, Texts.Marriage.RingAway.Format(Language.Pt, "Kin4"), ct);
        await HearsAsync(dan, Texts.Marriage.RingHere.Format(Language.Pt), ct);

        // the staff may look at what he wears
        await Server.OnTheTickAsync(() => Server.Player("Kin1").Groups.Add(PermGroup.OperatorGroup));
        await ana.ChatAsync("/view_equip Kin4", ct);
        await ana.WaitForAsync<ViewEquip>(null, Timeout, ct);

        // out, and not straight back in
        await Server.OnTheTickAsync(() => watcher().LeaveToExit());
        await Server.FollowWarpAsync("Kin4", dan, "Kin4", ct);
        var wars = Server.Services.GetRequiredService<GuildWarManager>();
        await Server.OnTheTickAsync(() =>
        {
            wars.Watch(watcher(), war.Id);
            (watcher().CopyPlace, watcher().WarpTo, At(watcher())).Should().Be((null, null, from));
        });
        await HearsAsync(dan, Texts.War.WatchWait.Format(Language.Pt), ct);
        await Task.Delay(TimeSpan.FromSeconds(10), ct);
        await Server.WaitOnTheTickAsync(() => wars.WatchWaits == 0, "the waits that are over are dropped", ct);
        await WatchAsync(dan, "Kin4", war, ct);
    }

    [Fact]
    public async Task OneWhoWatches_ComingInAndLeavingTheGame_IsToldToHisGuildAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (ana, cris, war) = await FightAsync("Told1", "Told2", "ToldA", "ToldB", ct);
        await using var _ = ana;
        await using var __ = cris;
        var (watcher, _) = await Server.EnterGameAsync("Told3", "Told3", ct);
        var (mate, _) = await Server.EnterGameAsync("Told4", "Told4", ct);
        await using var ___ = mate;
        var guild = await FoundAsync(Server.Player("Told3"), "ToldC");
        using (var scope = Server.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<IGuildManager>().AddMemberAsync(guild, Server.Player("Told4").Player.Id, 15, ct);
        }

        await Server.OnTheTickAsync(async () => await Server.Player("Told4").RefreshGuildAsync());
        var id = Server.Player("Told3").Player.Id;
        await mate.SyncAsync(ct);
        while (mate.TryTake<GuildMemberOnlinePacket>(null, out var _)) { } // those of the founding

        await WatchAsync(watcher, "Told3", war, ct); // a warp: he comes into the game again, as a watcher
        await mate.WaitForAsync<GuildMemberOnlinePacket>(p => p.PlayerId == id, Timeout, ct);
        while (mate.TryTake<GuildMemberOfflinePacket>(null, out var _)) { } // the one of the warp
        await watcher.DisposeAsync();
        await mate.WaitForAsync<GuildMemberOfflinePacket>(p => p.PlayerId == id, Timeout, ct);
    }

    private static (long Life, int? Left) Blessed(PlayerEntity player) =>
        (player.GetPoint(EPoint.MAX_HP), player.AffectSecondsLeft(GuildSkills.FirstAffect, EApplyType.MAX_HP_PCT));

    [Fact]
    public async Task AGuildSkillsEffect_IsStillThere_AfterAWarpAndOnTheWarMapAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (ana, cris, war) = await FightAsync("Carry1", "Carry2", "CarryA", "CarryB", ct);
        await using var _ = ana;
        await using var __ = cris;
        var wars = Server.Services.GetRequiredService<GuildWarManager>();

        // out of the war's copy first, to an open map
        await Server.OnTheTickAsync(() => ((PlayerEntity)Server.Player("Carry1")).LeaveToExit());
        await Server.FollowWarpAsync("Carry1", ana, "Carry1", ct);
        var (bare, blessed) = (0L, 0L);
        await Server.OnTheTickAsync(() =>
        {
            var player = (PlayerEntity)Server.Player("Carry1");
            bare = player.GetPoint(EPoint.MAX_HP);
            player.GiveGuildSkill(0, 20, 600);
            blessed = player.GetPoint(EPoint.MAX_HP);
            blessed.Should().BeGreaterThan(bare);
            player.Summon(player.PositionX + 500, player.PositionY); // a warp between open maps
        });
        await Server.FollowWarpAsync("Carry1", ana, "Carry1", ct);
        await Server.OnTheTickAsync(() =>
        {
            var (life, left) = Blessed((PlayerEntity)Server.Player("Carry1"));
            (life, left > 590).Should().Be((blessed, true));
            wars.Join(Server.Player("Carry1"));
        });
        await Server.FollowWarpAsync("Carry1", ana, "Carry1", ct);
        await Task.Delay(1500, ct);
        await Server.OnTheTickAsync(() =>
        {
            var player = (PlayerEntity)Server.Player("Carry1");
            player.OnWarCopy.Should().BeTrue();
            var (life, left) = Blessed(player);
            (life, left > 580).Should().Be((blessed, true));
        });
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ALogin_GivesNoGuildEffect_WhenTheWarEndedOrTheGuildChangedAsync(bool warEnded)
    {
        var ct = TestContext.Current.CancellationToken;
        var tag = warEnded ? "Over" : "Moved";
        var (ana, cris, war) = await FightAsync($"{tag}1", $"{tag}2", $"{tag}A", $"{tag}B", ct);
        await using var _ = ana;
        await using var __ = cris;
        var (ben, _) = await Server.EnterGameAsync($"{tag}3", $"{tag}3", ct);
        await using var ___ = ben;
        var id = 0u;
        await Server.OnTheTickAsync(() => id = Server.Player($"{tag}3").Player.Id);
        await MoveToAsync(id, null, war.A, ct);
        var bare = 0L;
        await Server.OnTheTickAsync(() =>
        {
            var player = (PlayerEntity)Server.Player($"{tag}3");
            player.RefreshPvpMode();
            player.Player.GuildId = war.A;
            bare = player.GetPoint(EPoint.MAX_HP);
            player.GiveGuildSkill(0, 20, 600);
        });
        await ben.DisposeAsync();
        await Server.WaitForTheSessionToEndAsync($"{tag}3", ct);

        if (warEnded)
        {
            await Server.OnTheTickAsync(() => war.EndsAt = DateTime.UtcNow);
            await HearsAsync(ana, Texts.War.Draw.Format(Language.Pt, $"{tag}B", 0, 0), ct);
        }
        else
        {
            await MoveToAsync(id, war.A, war.B, ct);
        }

        var (back, _) = await Server.EnterGameAsync($"{tag}3", $"{tag}3", ct);
        await using var ____ = back;
        await Server.OnTheTickAsync(() => Blessed((PlayerEntity)Server.Player($"{tag}3")).Should().Be((bare, (int?)null)));
    }

    [Theory]
    [InlineData("Unheard")]
    [InlineData("Recast")]
    [InlineData("Rewarp")]
    public async Task AnEffect_WaitsForAWarHeardOfLate_AndANewCastMeanwhileStandsAloneAsync(string tag)
    {
        var ct = TestContext.Current.CancellationToken;
        var cast = tag == "Recast";
        var (ana, cris, war) = await FightAsync($"{tag}1", $"{tag}2", $"{tag}A", $"{tag}B", ct);
        await using var _ = ana;
        await using var __ = cris;
        var wars = Server.Services.GetRequiredService<GuildWarManager>();
        await Server.OnTheTickAsync(() => ((PlayerEntity)Server.Player($"{tag}1")).LeaveToExit());
        await Server.FollowWarpAsync($"{tag}1", ana, $"{tag}1", ct);
        var blessed = 0L;
        await Server.OnTheTickAsync(() =>
        {
            var player = (PlayerEntity)Server.Player($"{tag}1");
            player.GiveGuildSkill(0, 20, 600);
            blessed = player.GetPoint(EPoint.MAX_HP);
        });
        await ana.DisposeAsync();
        await Server.WaitForTheSessionToEndAsync($"{tag}1", ct);

        // the process as it is before it hears that the war runs
        var startsAt = war.StartsAt;
        await Server.OnTheTickAsync(() => Hear(wars, war, GuildWarStatus.Waiting, DateTime.UtcNow.AddDays(1), ct));
        var (back, _) = await Server.EnterGameAsync($"{tag}1", $"{tag}1", ct);
        await using var ___ = back;
        await Task.Delay(2500, ct);
        if (tag == "Rewarp")
        {
            // a second warp while held: saved again, with what is left
            await Server.OnTheTickAsync(() =>
            {
                var player = (PlayerEntity)Server.Player($"{tag}1");
                player.Summon(player.PositionX + 500, player.PositionY);
            });
            await Server.FollowWarpAsync($"{tag}1", back, $"{tag}1", ct);
            await Task.Delay(2500, ct);
        }

        await Server.OnTheTickAsync(() =>
        {
            var player = (PlayerEntity)Server.Player($"{tag}1");
            Blessed(player).Left.Should().BeNull("held, with no point added");
            Hear(wars, war, GuildWarStatus.OnWar, startsAt, ct);
            if (cast) player.GiveGuildSkill(0, 20, 100);
        });
        await Task.Delay(1500, ct);
        await Server.OnTheTickAsync(() =>
        {
            var (life, left) = Blessed((PlayerEntity)Server.Player($"{tag}1"));
            life.Should().Be(blessed, "one effect");
            if (cast) left.Should().BeInRange(90, 100, "the new cast, not the held one");
            else left.Should().BeInRange(560, tag == "Rewarp" ? 594 : 597, "what was saved, less the waits");
        });
    }

    [Theory]
    [InlineData("Bare")]
    [InlineData("Under")]
    [InlineData("Other")]
    public async Task AHeldEffect_IsNotGiven_WithoutItsGuild_AfterADungeonsEntry_OrAfterAnotherGuildsCastAsync(string tag)
    {
        var ct = TestContext.Current.CancellationToken;
        var (ana, cris, war) = await FightAsync($"{tag}1", $"{tag}2", $"{tag}A", $"{tag}B", ct);
        await using var _ = ana;
        await using var __ = cris;
        var wars = Server.Services.GetRequiredService<GuildWarManager>();
        await Server.OnTheTickAsync(() => ((PlayerEntity)Server.Player($"{tag}1")).LeaveToExit());
        await Server.FollowWarpAsync($"{tag}1", ana, $"{tag}1", ct);
        var (id, bare) = (0u, 0L);
        await Server.OnTheTickAsync(() =>
        {
            var player = (PlayerEntity)Server.Player($"{tag}1");
            (id, bare) = (player.Player.Id, player.GetPoint(EPoint.MAX_HP));
            player.GiveGuildSkill(0, 20, 600);
        });
        await ana.DisposeAsync();
        await Server.WaitForTheSessionToEndAsync($"{tag}1", ct);
        if (tag == "Bare")
        {
            using var scope = Server.Services.CreateScope();
            var rows = scope.ServiceProvider.GetRequiredService<GameDbContext>().PlayerAffects;
            (await rows.Where(x => x.PlayerId == id && x.Type == SavedAffectRows.GuildOfEffects).ExecuteDeleteAsync(ct)).Should().Be(1);
        }

        var startsAt = war.StartsAt;
        if (tag != "Bare") await Server.OnTheTickAsync(() => Hear(wars, war, GuildWarStatus.Waiting, DateTime.UtcNow.AddDays(1), ct));
        var (back, _) = await Server.EnterGameAsync($"{tag}1", $"{tag}1", ct);
        await using var ___ = back;
        await Server.OnTheTickAsync(() =>
        {
            var player = (PlayerEntity)Server.Player($"{tag}1");
            if (tag == "Under")
            {
                // a place in a copy, given and taken back: the way in alone ends what was held
                var copy = World.MakeCopy(GuildWarMapServer.Arena)!;
                var at = ((int)copy.Position.X + 4800, (int)copy.Position.Y + 5200);
                World.Enter(id, copy, at, (player.PositionX, player.PositionY)).Should().NotBeNull();
                World.RemovePlace(id);
                player.CopyPlace = null;
                copy.Closing = true;
            }

            if (tag == "Other")
            {
                player.Player.GuildId = war.B;
                player.GiveGuildSkill(1, 20, 100);
                var rows = player.AffectsToSave();
                rows.Should().NotContain(r => r.Type == GuildSkills.FirstAffect, "it was another guild's");
                rows.Should().ContainSingle(r => r.Type == SavedAffectRows.GuildOfEffects).Which.Value.Should().Be((int)war.B);
                player.Player.GuildId = war.A;
            }

            if (tag != "Bare") Hear(wars, war, GuildWarStatus.OnWar, startsAt, ct);
        });
        await Task.Delay(1500, ct);
        await Server.OnTheTickAsync(() => Blessed((PlayerEntity)Server.Player($"{tag}1")).Should().Be((bare, (int?)null)));
    }

    /// <summary>Moves a war's state the way a message would, and publishes the running pairs. On the tick</summary>
    private static void Hear(GuildWarManager wars, War war, GuildWarStatus status, DateTime startsAt, CancellationToken ct)
    {
        (war.Status, war.StartsAt) = (status, startsAt);
        wars.ReadWars = _ => Task.FromResult(Array.Empty<StoredWar>());
        wars.LoadWarsAsync(ct).IsCompletedSuccessfully.Should().BeTrue();
        wars.ReadWars = null; // the server is shared: a later test loads the wars from the database
    }

    private async Task MoveToAsync(uint player, uint? from, uint to, CancellationToken ct)
    {
        using var scope = Server.Services.CreateScope();
        var guilds = scope.ServiceProvider.GetRequiredService<IGuildManager>();
        if (from is { } old) await guilds.RemoveMemberAsync(player, ct);
        // written straight into the table: the game lets nobody join a guild at war, and these scenarios need one who did
        var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
        db.GuildMembers.Add(new Pallasite.Game.Persistence.Entities.Guilds.GuildMember { PlayerId = player, GuildId = to, RankPosition = 5 });
        await db.SaveChangesAsync(ct);
        await db.Players.Where(x => x.Id == player).ExecuteUpdateAsync(x => x.SetProperty(p => p.GuildId, to), ct);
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
        var id = await store.DeclareAsync(alpha, bravo, alpha, 1, now, now.AddMinutes(5), TimeSpan.Zero, token: ct);
        await store.AcceptAsync(id, now, now.AddHours(1), ct);
        await store.StartAsync(id, ct);
        await Server.Services.GetRequiredService<GuildWarManager>().LoadWarsAsync(ct);

        await SaysAsync(ana, Texts.War.MapCancelled.Format(Language.Pt, "ArenaC", "ArenaD"), ct);
        (await store.StateAsync(id, ct))!.Value.Status.Should().Be(Pallasite.Game.Persistence.Entities.Guilds.GuildWarStatus.Dropped);
    }
}
