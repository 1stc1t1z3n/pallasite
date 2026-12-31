using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Players;
using Pallasite.API.Packets;
using Pallasite.API.Packets.Exchange;
using Pallasite.API.Packets.PrivateShop;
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
public partial class KingdomWarTests
{
    private const uint Administrator = KingdomWarFileTests.Administrator;
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    private static string Pt(Text text, params object[] args) => text.Format(Language.Pt, args);

    private static async Task<TestServer> StartAsync(int? places = null, TimeProvider? clock = null, string? regen = null, int keyHold = 0, int roundPoints = 250)
    {
        var server = new TestServer
        {
            Npcs = [Administrator, KingdomWarFileTests.Seal],
            KingdomWar = KingdomWarFileTests.Json(listed: regen is null),
            DataFiles = regen is null ? new Dictionary<string, string>() : new Dictionary<string, string>
            {
                ["group.txt"] = "Group\tPack\n{\n\tVnum\t900\n\tLeader\tDog\t101\n\t1\tDog\t101\n\t2\tDog\t101\n}\n",
                [$"maps/{KingdomWarFileTests.Access}/regen.txt"] = regen,
            },
            MoreMaps = KingdomWarFileTests.WarMaps,
            ReplaceServices = services =>
            {
                if (clock is not null) services.AddSingleton(clock);
            },
            GameSettings = o =>
            {
                o.Portals.WarpSeconds = 0;
                o.Dungeons.AbsentSeconds = 10; // a war's places outlast it
                o.KingdomWar.Enabled = true;
                if (places is { } limit) o.KingdomWar.Places = limit; // else the default
                o.KingdomWar.GateSeconds = 1;
                o.KingdomWar.RoundPoints = roundPoints;
                o.KingdomWar.KeyHoldSeconds = keyHold;
                o.Restart.TownSeconds = 0;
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

    // S2-54: who fights in the war does not turn invisible there
    [Fact]
    public async Task AFighterOfTheWar_CannotBeginToWatchAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync();
        await using var staff = await OpenAsync(server, ct);
        await using var red = await EnterAsync(server, "Guerreiro1", ct);
        var npc = await AdministratorAsync(server, "Guerreiro1", ct);
        await GoInAsync(server, red, "Guerreiro1", npc, ct);

        await server.OnTheTickAsync(() =>
        {
            var fighter = Of(server, "Guerreiro1");
            fighter.Groups.Add(PermGroup.OperatorGroup);
            War(server).Fights(fighter).Should().BeTrue();
            fighter.ToggleWatching().Should().BeNull();
            fighter.Invisible.Should().BeFalse();
        });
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
            Of(server, "Guerreiro1").Map.Should().BeSameAs(run.Grounds[EEmpire.SHINSOO].Copy);
            Of(server, "Guerreiro2").Map.Should().BeSameAs(run.Grounds[EEmpire.CHUNJO].Copy, "each kingdom has its own ground");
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
        await GmCommandChangeTests.SaysAsync(server, "kingdomwar", "war: no war -> open, 0 signed up", ct);
        await GmCommandChangeTests.SaysAsync(server, "kingdomwar", "war: open, 2 signed up -> no war", ct);
        await GmCommandChangeTests.SaysAsync(server, "kingdomwar", "war announced in 10 min", ct);
        server.Logs.Should().Contain(l => l.Contains("Marechal (account ", StringComparison.Ordinal) && l.Contains("used stop: open, 2 signed up -> no war", StringComparison.Ordinal));
    }

    [Fact]
    public async Task TheDefaultPlacesOfAKingdom_Fill_AndTheNextOneIsRefusedAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync();
        await using var staff = await OpenAsync(server, ct);
        await using var last = await EnterAsync(server, "Guerreiro1", ct, account: "guerreiro");
        await using var late = await EnterAsync(server, "Guerreiro3", ct);
        var npc = await AdministratorAsync(server, "Guerreiro1", ct);
        await server.OnTheTickAsync(() =>
        {
            // all the places but one, taken without bots: a place is a fighter of the war
            for (uint i = 0; i < 99; i++) War(server).Current!.Fighters[Guid.NewGuid()] = new(1_000_000 + i, EEmpire.SHINSOO);
        });

        await AskAsync(last, npc, ct);
        await server.FollowWarpAsync("guerreiro", last, "Guerreiro1", ct);
        await AskAsync(late, npc, ct);

        await SaidAsync(late, Pt(Texts.KingdomWar.Full), ct);
        await server.OnTheTickAsync(() => War(server).Current!.Of(EEmpire.SHINSOO).Should().Be(100));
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
            Of(server, "Guerreiro1").Map.Should().BeSameAs(War(server).Current!.Grounds[EEmpire.SHINSOO].Copy);
            Of(server, "Guerreiro1").SetPoint(EPoint.LEVEL, 3); // the lowest of the war's levels is in
        });
        await back.DisposeAsync();
        var (again, _) = await server.EnterGameAsync("guerreiro", "Guerreiro1", ct);
        await server.OnTheTickAsync(() =>
        {
            Of(server, "Guerreiro1").Map.Should().BeSameAs(War(server).Current!.Grounds[EEmpire.SHINSOO].Copy);
            Of(server, "Guerreiro1").SetPoint(EPoint.LEVEL, 2);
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

    private sealed class Clock : TimeProvider
    {
        private long _ahead;
        public override DateTimeOffset GetUtcNow() => base.GetUtcNow() + TimeSpan.FromTicks(Interlocked.Read(ref _ahead));
        public override long GetTimestamp() => base.GetTimestamp() + (long)((double)Interlocked.Read(ref _ahead) / TimeSpan.TicksPerSecond * TimestampFrequency);
        public void Advance(TimeSpan by) => Interlocked.Add(ref _ahead, by.Ticks);
    }

    [Fact]
    public async Task AServerStop_SendsWhoSignedUpWhereHeCameFromAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync();
        var staff = await OpenAsync(server, ct);
        var one = await EnterAsync(server, "Guerreiro1", ct);
        var two = await EnterAsync(server, "Guerreiro2", ct, kingdom: EEmpire.CHUNJO);
        var npc = await AdministratorAsync(server, "Guerreiro1", ct);
        await GoInAsync(server, one, "Guerreiro1", npc, ct);
        await GoInAsync(server, two, "Guerreiro2", npc, ct);

        await server.RestartAsync();
        await staff.DisposeAsync();
        await one.DisposeAsync();
        await two.DisposeAsync();

        foreach (var name in (string[])["Guerreiro1", "Guerreiro2"])
        {
            var (bot, _) = await server.EnterGameAsync(name.ToLowerInvariant(), name, ct);
            await using var back = bot;
            await server.OnTheTickAsync(() => Of(server, name).Map!.Name.Should().Be(TestServer.MapName));
        }

        await server.OnTheTickAsync(() => War(server).Current.Should().BeNull("a war does not outlast the server"));
    }

    [Fact]
    public async Task AServerStopInAFight_GivesNoBonus_AndEverybodyIsHomeAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync();
        var staff = await OpenAsync(server, ct);
        var (red, yellow, blue) = await ThreeOnTheLandAsync(server, ct);
        await server.OnTheTickAsync(() => Kill(server, Red, Yellow));

        await server.RestartAsync();
        await staff.DisposeAsync();
        await red.DisposeAsync();
        await yellow.DisposeAsync();
        await blue.DisposeAsync();

        foreach (var name in (string[])[Red, Yellow, Blue])
        {
            var (bot, _) = await server.EnterGameAsync(name.ToLowerInvariant(), name, ct);
            await using var back = bot;
            await server.OnTheTickAsync(() =>
            {
                Of(server, name).Map!.Name.Should().Be(TestServer.MapName);
                Of(server, name).WarDropBonus.Should().Be(0);
            });
        }

        await server.OnTheTickAsync(() => War(server).Current.Should().BeNull());
    }

    [Fact]
    public async Task WhoIsAwayLosesHisPlace_AndOneAccountHasOneCharacterAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new Clock();
        await using var server = await StartAsync(places: 1, clock: clock);
        await using var staff = await OpenAsync(server, ct);
        var first = await EnterAsync(server, "Guerreiro1", ct);
        await using var second = await EnterAsync(server, "Guerreiro2", ct);
        await using var twin = await EnterAsync(server, "Guerreiro3", ct, kingdom: EEmpire.CHUNJO);
        await using var other = await EnterAsync(server, "Guerreiro4", ct, kingdom: EEmpire.CHUNJO);
        var npc = await AdministratorAsync(server, "Guerreiro1", ct);

        // two characters of one account in one step of the tick: one gets in
        await server.OnTheTickAsync(() =>
        {
            Of(server, "Guerreiro4").Player.AccountId = Of(server, "Guerreiro3").Player.AccountId;
            War(server).Enter(Of(server, "Guerreiro3"));
            War(server).Enter(Of(server, "Guerreiro4"));
            War(server).Current!.Fighters.Should().ContainSingle().Which.Value.Character.Should().Be(Of(server, "Guerreiro3").Player.Id);
            Of(server, "Guerreiro4").CopyPlace.Should().BeNull();
        });

        await GoInAsync(server, first, "Guerreiro1", npc, ct);
        await AskAsync(second, npc, ct);
        await SaidAsync(second, Pt(Texts.KingdomWar.Full), ct);

        // away for ten minutes: the next one has his place, and with no room he is told and stays home
        await first.DisposeAsync();
        await server.WaitOnTheTickAsync(() => War(server).Current!.Fighters.Values.Any(f => f.Kingdom == EEmpire.SHINSOO && f.AwaySince is not null), "seen away", ct);
        clock.Advance(TimeSpan.FromMinutes(11));
        await server.WaitOnTheTickAsync(() => War(server).Current!.Of(EEmpire.SHINSOO) == 0, "the place given back", ct);
        await GoInAsync(server, second, "Guerreiro2", npc, ct);
        var (again, _) = await server.EnterGameAsync("guerreiro1", "Guerreiro1", ct);
        await using var back = again;
        await server.OnTheTickAsync(() => Of(server, "Guerreiro1").Map!.Name.Should().Be(TestServer.MapName));
        await AskAsync(back, npc, ct);
        await SaidAsync(back, Pt(Texts.KingdomWar.Full), ct);
    }

    [Fact]
    public async Task AnOpenWindowOrAStepAway_KeepsHimOut_AndAStopIsNotFollowedAtOnceAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync();
        await using var staff = await OpenAsync(server, ct);
        await using var one = await EnterAsync(server, "Guerreiro1", ct);
        await using var two = await EnterAsync(server, "Guerreiro2", ct);
        await using var seller = await EnterAsync(server, "Vendedor", ct);
        await using var keeper = await EnterAsync(server, "Armazem", ct);
        var npc = await AdministratorAsync(server, "Guerreiro1", ct);
        var guard = server.SpawnMonster(Administrator, TestServer.StartX + 300, TestServer.StartY);

        await one.SendAsync(new ExchangeRequest { Action = ExchangeAction.Start, Arg1 = await server.ReadAsync(() => Of(server, "Guerreiro2").Vid) }, ct);
        await server.WaitOnTheTickAsync(() => Of(server, "Guerreiro1").Trade is not null, "a trade", ct);
        var sword = await server.GiveItemAsync(Of(server, "Vendedor"), TestServer.Sword);
        await server.GiveItemAsync(Of(server, "Vendedor"), 50200);
        await seller.SendAsync(new MyShopBuild
        {
            Sign = "Loja", Items = [new MyShopItem { ItemId = sword.ItemId, Count = 1, Window = sword.Window, Position = (ushort)sword.Position, Price = 300, DisplayPosition = 0 }],
        }, ct);
        await server.WaitOnTheTickAsync(() => Of(server, "Vendedor").OwnShop is not null, "a shop", ct);
        await server.WaitOnTheTickAsync(() => Of(server, "Armazem").Map?.GetEntity(guard.Vid) is not null, "the storage keeper", ct);
        await server.OnTheTickAsync(() =>
        {
            Of(server, "Armazem").Storage.Open(Of(server, "Armazem"), guard);
            Of(server, "Armazem").Storage.IsActive.Should().BeTrue();
            foreach (var name in (string[])["Guerreiro1", "Vendedor", "Armazem"])
            {
                War(server).Enter(Of(server, name));
                Of(server, name).CopyPlace.Should().BeNull($"{name} has a window open");
            }
        });

        // walks off with the Administrator's question open
        await keeper.DisposeAsync();
        await two.SendAsync(new ExchangeRequest { Action = ExchangeAction.Cancel }, ct);
        await server.WaitOnTheTickAsync(() => Of(server, "Guerreiro2").Trade is null, "no trade", ct);
        await two.SendAsync(new ClickNpc { Vid = npc }, ct);
        await two.WaitForAsync<QuestScript>(s => s.Source.Contains(Pt(Texts.KingdomWar.Hello), StringComparison.Ordinal), Timeout, ct);
        await server.OnTheTickAsync(() => Of(server, "Guerreiro2").PlaceAt(TestServer.StartX + 20_000, TestServer.StartY));
        await two.AnswerQuestAsync(0, ct);
        await Task.Delay(500, ct);
        await server.OnTheTickAsync(() =>
        {
            Of(server, "Guerreiro2").CopyPlace.Should().BeNull("he walked off");
            War(server).Current!.Fighters.Should().BeEmpty();
            War(server).Stop().Should().BeNull();
            War(server).Open().Should().Be(Texts.KingdomWar.StillClosing);
        });
        await server.WaitOnTheTickAsync(() => War(server).Open() is null, "open again when the last war closed", ct);
    }
}
