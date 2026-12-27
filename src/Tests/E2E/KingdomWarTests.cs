using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Players;
using Pallasite.API.Packets;
using Pallasite.API.Packets.Exchange;
using Pallasite.API.Packets.Quest;
using Pallasite.Game;
using Pallasite.Game.Extensions;
using Pallasite.Game.Persistence.Entities;
using Pallasite.Game.KingdomWar;
using Pallasite.Game.World;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>A war that is on (CG-13, KW-2): the call, the sign-up, the access grounds and the stop</summary>
public class KingdomWarTests
{
    private const uint Administrator = KingdomWarFileTests.Administrator;
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    private static string Pt(Text text, params object[] args) => text.Format(Language.Pt, args);

    private static async Task<TestServer> StartAsync(int places = 66)
    {
        var server = new TestServer
        {
            Npcs = [Administrator, KingdomWarFileTests.Seal],
            KingdomWar = KingdomWarFileTests.Json(),
            MoreMaps = KingdomWarFileTests.WarMaps,
            GameSettings = o =>
            {
                o.Portals.WarpSeconds = 0;
                o.Dungeons.AbsentSeconds = 10; // a war's places outlast it
                o.KingdomWar.Enabled = true;
                o.KingdomWar.Places = places;
                (o.KingdomWar.MinLevel, o.KingdomWar.MaxLevel) = (3, 4); // the seed has five levels
                o.Maps.Closed = [KingdomWarFileTests.Access, KingdomWarFileTests.Holy];
            },
        };
        await server.InitializeAsync();
        return server;
    }

    private static async Task<HeadlessClient> EnterAsync(TestServer server, string name, CancellationToken ct, int level = 3,
        EEmpire kingdom = EEmpire.SHINSOO, string? account = null)
    {
        var (bot, _) = await server.EnterGameAsync(account ?? name.ToLowerInvariant(), name, ct);
        await server.OnTheTickAsync(() =>
        {
            Of(server, name).SetPoint(EPoint.LEVEL, (uint)level);
            (Of(server, name).Empire, Of(server, name).Player.Empire) = (kingdom, kingdom);
        });
        return bot;
    }

    private static PlayerEntity Of(TestServer server, string name) => (PlayerEntity)server.Player(name);

    private static KingdomWarService War(TestServer server) => server.Services.GetRequiredService<KingdomWarService>();

    private static Task<ChatOutcoming> SaidAsync(HeadlessClient bot, string line, CancellationToken ct) => bot.WaitForAsync<ChatOutcoming>(m => m.Message == line, Timeout, ct);

    private static async Task<uint> AdministratorAsync(TestServer server, string seenBy, CancellationToken ct)
    {
        var npc = server.SpawnMonster(Administrator, TestServer.StartX + 300, TestServer.StartY);
        await server.WaitOnTheTickAsync(() => server.Player(seenBy).Map?.GetEntity(npc.Vid) is not null, "the administrator on the map", ct);
        return npc.Vid;
    }

    private static async Task AskAsync(HeadlessClient bot, uint npc, CancellationToken ct)
    {
        await bot.SendAsync(new ClickNpc { Vid = npc }, ct);
        await bot.WaitForAsync<QuestScript>(s => s.Source.Contains(Pt(Texts.KingdomWar.Hello), StringComparison.Ordinal), Timeout, ct);
        await bot.AnswerQuestAsync(0, ct);
    }

    private static async Task GoInAsync(TestServer server, HeadlessClient bot, string name, uint npc, CancellationToken ct)
    {
        await AskAsync(bot, npc, ct);
        await server.FollowWarpAsync(name.ToLowerInvariant(), bot, name, ct);
    }

    private static async Task<HeadlessClient> OpenAsync(TestServer server, CancellationToken ct)
    {
        var staff = await EnterAsync(server, "Marechal", ct);
        await server.OnTheTickAsync(() => Of(server, "Marechal").Groups.Add(PermGroup.OperatorGroup));
        await staff.ChatAsync("/kingdomwar open", ct);
        await SaidAsync(staff, Pt(Texts.KingdomWar.Opened), ct);
        return staff;
    }

    [Fact]
    public async Task TwoKingdomsSignUp_AndAStopSendsThemHomeAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync();
        await using var staff = await OpenAsync(server, ct);
        await using var red = await EnterAsync(server, "Guerreiro1", ct);
        await using var yellow = await EnterAsync(server, "Guerreiro2", ct, kingdom: EEmpire.CHUNJO);
        await using var young = await EnterAsync(server, "Novato", ct, level: 2);
        var npc = await AdministratorAsync(server, "Guerreiro1", ct);
        var town = await server.ReadAsync(() => Of(server, "Guerreiro1").Map);

        await AskAsync(staff, npc, ct);
        await SaidAsync(staff, Pt(Texts.KingdomWar.NotForStaff), ct);
        await AskAsync(young, npc, ct);
        await SaidAsync(young, Pt(Texts.KingdomWar.Level, 3, 4), ct);
        await GoInAsync(server, red, "Guerreiro1", npc, ct);
        await GoInAsync(server, yellow, "Guerreiro2", npc, ct);
        await server.OnTheTickAsync(() =>
        {
            var run = War(server).Current!;
            run.Fighters.Should().HaveCount(2);
            Of(server, "Guerreiro1").Map.Should().BeSameAs(run.Grounds[EEmpire.SHINSOO]);
            Of(server, "Guerreiro2").Map.Should().BeSameAs(run.Grounds[EEmpire.CHUNJO], "each kingdom has its own ground");
            Of(server, "Novato").Map.Should().BeSameAs(town);
        });

        await staff.ChatAsync("/kingdomwar status", ct);
        await SaidAsync(staff, Pt(Texts.KingdomWar.Status, Pt(Texts.KingdomWar.IsOpen), 1, 1, 1, 1, 0, 0), ct);
        await staff.ChatAsync("/kingdomwar stop", ct);
        await server.FollowWarpAsync("guerreiro1", red, "Guerreiro1", ct);
        await server.FollowWarpAsync("guerreiro2", yellow, "Guerreiro2", ct);
        await server.OnTheTickAsync(() =>
        {
            Of(server, "Guerreiro1").Map.Should().BeSameAs(town);
            Of(server, "Guerreiro2").Map.Should().BeSameAs(town);
            War(server).Current.Should().BeNull();
        });
        await staff.ChatAsync("/kingdomwar announce 10", ct);
        await SaidAsync(red, Pt(Texts.KingdomWar.Soon, 10), ct);
        server.Logs.Should().Contain(l => l.Contains("Marechal used stop: open, 2 signed up -> no war", StringComparison.Ordinal));
    }

    [Fact]
    public async Task OneCharacterAnAccount_PlacesCloseAndTheLoginBackAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync(places: 1);
        await using var staff = await OpenAsync(server, ct);
        var first = await EnterAsync(server, "Guerreiro1", ct, account: "guerreiro");
        await using var late = await EnterAsync(server, "Guerreiro3", ct);
        var npc = await AdministratorAsync(server, "Guerreiro1", ct);
        var town = await server.ReadAsync(() => Of(server, "Guerreiro1").Map);
        await AskAsync(first, npc, ct);
        await server.FollowWarpAsync("guerreiro", first, "Guerreiro1", ct);

        await AskAsync(late, npc, ct);
        await SaidAsync(late, Pt(Texts.KingdomWar.Full), ct);
        await staff.ChatAsync("/kingdomwar close", ct);
        await SaidAsync(late, Pt(Texts.KingdomWar.SignUpClosed), ct); // the notice
        await AskAsync(late, npc, ct);
        await SaidAsync(late, Pt(Texts.KingdomWar.SignUpClosed), ct);

        // the account is bound to the one who signed up
        await first.DisposeAsync();
        await using (var other = await EnterAsync(server, "Segundo", ct, account: "guerreiro"))
        {
            await AskAsync(other, npc, ct);
            await SaidAsync(other, Pt(Texts.KingdomWar.OneCharacter), ct);
        }

        await Task.Delay(TimeSpan.FromSeconds(12), ct); // longer than a dungeon would keep his place

        // who signed up logs in on the ground again, and a level gained there changes nothing
        var (back, _) = await server.EnterGameAsync("guerreiro", "Guerreiro1", ct);
        await server.OnTheTickAsync(() =>
        {
            Of(server, "Guerreiro1").Map.Should().BeSameAs(War(server).Current!.Grounds[EEmpire.SHINSOO]);
            Of(server, "Guerreiro1").SetPoint(EPoint.LEVEL, 5);
        });
        await back.DisposeAsync();
        var (again, _) = await server.EnterGameAsync("guerreiro", "Guerreiro1", ct);
        await server.OnTheTickAsync(() =>
        {
            Of(server, "Guerreiro1").Map.Should().BeSameAs(War(server).Current!.Grounds[EEmpire.SHINSOO]);
            Of(server, "Guerreiro1").SetPoint(EPoint.LEVEL, 1);
        });

        // one under the war's levels logs in where he came from
        await again.DisposeAsync();
        var (out_, _) = await server.EnterGameAsync("guerreiro", "Guerreiro1", ct);
        await using var sent = out_;
        await server.OnTheTickAsync(() => Of(server, "Guerreiro1").Map.Should().BeSameAs(town));
    }

    [Fact]
    public async Task OnAWarGround_DuelsTradeAndTravelAreRefusedAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync();
        await using var staff = await OpenAsync(server, ct);
        await using var one = await EnterAsync(server, "Guerreiro1", ct);
        await using var two = await EnterAsync(server, "Guerreiro2", ct);
        await using var free = await EnterAsync(server, "Civil1", ct);
        await using var friend = await EnterAsync(server, "Civil2", ct);
        var npc = await AdministratorAsync(server, "Guerreiro1", ct);
        await GoInAsync(server, one, "Guerreiro1", npc, ct);
        await GoInAsync(server, two, "Guerreiro2", npc, ct);
        await server.WaitOnTheTickAsync(() => Of(server, "Guerreiro1").Map!.GetEntity(Of(server, "Guerreiro2").Vid) is not null, "both on the ground", ct);

        await one.ChatAsync("/pvp Guerreiro2", ct);
        await SaidAsync(one, Pt(Texts.KingdomWar.NotHere), ct);
        await one.SendAsync(new ExchangeRequest { Action = ExchangeAction.Start, Arg1 = await server.ReadAsync(() => Of(server, "Guerreiro2").Vid) }, ct);
        await SaidAsync(one, Pt(Texts.KingdomWar.NotHere), ct);
        await free.SendAsync(new ExchangeRequest { Action = ExchangeAction.Start, Arg1 = await server.ReadAsync(() => Of(server, "Civil2").Vid) }, ct);
        await server.WaitOnTheTickAsync(() => Of(server, "Civil1").Trade is not null, "a trade outside the war", ct);
        await server.OnTheTickAsync(() =>
        {
            var (a, b) = (Of(server, "Guerreiro1"), Of(server, "Guerreiro2"));
            a.Trade.Should().BeNull();
            a.WhyNotTravel()!.Value.Text.Should().Be(Texts.KingdomWar.NotHere);
            a.TownForScroll().Should().BeNull("no scroll of the city there");
            a.WhyNot(Activity.OpenShop)!.Value.Reason.Should().Be(Reason.Copy);
            Of(server, "Civil2").TownForScroll().Should().NotBeNull();
            server.Services.GetRequiredService<PvpManager>().CanAttack(a, b, out _).Should().BeFalse("the two are of one kingdom");
        });
    }
}
