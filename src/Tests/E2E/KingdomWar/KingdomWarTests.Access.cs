using AwesomeAssertions;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Combat;
using Pallasite.API.Packets;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Pallasite.Game;
using Pallasite.Game.Extensions;
using Pallasite.Game.World;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>The access grounds (CG-13, KW-3): the boss and its key, the seal and the gate, the access time, a fall there and the monsters of a regen file</summary>
public partial class KingdomWarTests
{
    private static KingdomGroundView Ground(TestServer server, EEmpire kingdom) => new(War(server).Current!.Grounds[kingdom].Copy,
        War(server).Current!.Grounds[kingdom].Boss!, War(server).Current!.Grounds[kingdom].Seal!);

    private sealed record KingdomGroundView(Map Map, MonsterEntity Boss, MonsterEntity Seal);

    private static ItemInstanceView? Key(TestServer server, string name) => Of(server, name).Keys?.Keys.Select(k => new ItemInstanceView(k.Window, (ushort)k.Position)).FirstOrDefault();

    private sealed record ItemInstanceView(Pallasite.API.Game.Types.Items.WindowType Window, ushort Position);

    private static List<GroundItem> KeysDown(TestServer server, EEmpire kingdom) =>
        War(server).Current!.Grounds[kingdom].Copy.Entities.OfType<GroundItem>().Where(g => !g.Gone && g.KeyOf is not null).ToList();

    private static async Task KillBossAsync(TestServer server, string name, EEmpire kingdom, CancellationToken ct)
    {
        await server.WaitOnTheTickAsync(() => Of(server, name).Map!.GetEntity(Ground(server, kingdom).Seal.Vid) is not null, "the ground filled", ct);
        await server.OnTheTickAsync(() => Ground(server, kingdom).Boss.Damage(Of(server, name), EDamageType.NORMAL, 1_000_000));
    }

    private static async Task GiveToSealAsync(TestServer server, HeadlessClient bot, string name, EEmpire kingdom, CancellationToken ct)
    {
        var (seal, key) = await server.ReadAsync(() => (Ground(server, kingdom).Seal.Vid, Key(server, name)!));
        await bot.SendAsync(new ItemGive { TargetVid = seal, Window = key.Window, Position = key.Position, Count = 1 }, ct);
    }

    [Fact]
    public async Task TheBossGivesTheKey_AndTheSealMovesThatKingdomAloneAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync();
        await using var staff = await OpenAsync(server, ct);
        var red = await EnterAsync(server, "Guerreiro1", ct);
        await using var low = await EnterAsync(server, "Guerreiro2", ct);
        await using var late = await EnterAsync(server, "Guerreiro3", ct);
        await using var yellow = await EnterAsync(server, "Guerreiro4", ct, kingdom: EEmpire.CHUNJO);
        var npc = await AdministratorAsync(server, "Guerreiro1", ct);
        await GoInAsync(server, red, "Guerreiro1", npc, ct);
        await GoInAsync(server, low, "Guerreiro2", npc, ct);
        await GoInAsync(server, yellow, "Guerreiro4", npc, ct);

        await KillBossAsync(server, "Guerreiro1", EEmpire.SHINSOO, ct);
        await server.WaitOnTheTickAsync(() => Key(server, "Guerreiro1") is not null, "the key in the bag of who killed the boss", ct);
        await server.OnTheTickAsync(() => Of(server, "Guerreiro2").SetPoint(EPoint.LEVEL, 2));
        await GiveToSealAsync(server, red, "Guerreiro1", EEmpire.SHINSOO, ct);
        await SaidAsync(yellow, Pt(Texts.KingdomWar.Gate, "Vermelho", "Amarelo, Azul"), ct);

        // admitted no more from the moment the key is on the seal
        await AskAsync(late, npc, ct);
        await SaidAsync(late, Pt(Texts.KingdomWar.GateOpened), ct);

        await server.FollowWarpAsync("guerreiro1", red, "Guerreiro1", ct);
        await server.FollowWarpAsync("guerreiro2", low, "Guerreiro2", ct);
        await server.WaitOnTheTickAsync(() => Of(server, "Guerreiro1").Map == War(server).Current!.Land, "on the Holy Land", ct);
        await server.WaitOnTheTickAsync(() => Of(server, "Guerreiro2").Map!.Name == TestServer.MapName, "under the war's levels at the gate: home", ct);
        await server.OnTheTickAsync(() =>
        {
            Of(server, "Guerreiro4").Map.Should().BeSameAs(War(server).Current!.Grounds[EEmpire.CHUNJO].Copy, "its gate is shut");
            Of(server, "Guerreiro1").Keys.Should().BeNullOrEmpty();
            KeysDown(server, EEmpire.SHINSOO).Should().BeEmpty("a key that opened its gate does not come again");
        });

        // a logout on the Holy Land comes back there
        await red.DisposeAsync();
        var (again, _) = await server.EnterGameAsync("guerreiro1", "Guerreiro1", ct);
        await using var back = again;
        await server.OnTheTickAsync(() => Of(server, "Guerreiro1").Map.Should().BeSameAs(War(server).Current!.Land));
    }

    [Fact]
    public async Task AFallSendsToTheVillage_AndTheKeyLiesAtTheBossForTheKingdomAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync();
        await using var staff = await OpenAsync(server, ct);
        await using var one = await EnterAsync(server, "Guerreiro1", ct);
        var two = await EnterAsync(server, "Guerreiro2", ct);
        var npc = await AdministratorAsync(server, "Guerreiro1", ct);
        await GoInAsync(server, one, "Guerreiro1", npc, ct);
        await GoInAsync(server, two, "Guerreiro2", npc, ct);
        await KillBossAsync(server, "Guerreiro1", EEmpire.SHINSOO, ct);

        await server.OnTheTickAsync(() => Of(server, "Guerreiro1").Die());
        await server.WaitOnTheTickAsync(() => KeysDown(server, EEmpire.SHINSOO).Count == 1, "the key at the boss's place", ct);
        await server.OnTheTickAsync(async () =>
        {
            Of(server, "Guerreiro1").Keys.Should().BeNullOrEmpty();
            await Of(server, "Guerreiro2").PickupAsync(KeysDown(server, EEmpire.SHINSOO)[0]);
            Key(server, "Guerreiro2").Should().NotBeNull();
        });

        // a logout takes it from the bag and it lies at the boss's place again
        await two.DisposeAsync();
        await server.WaitOnTheTickAsync(() => KeysDown(server, EEmpire.SHINSOO).Count == 1, "the key back", ct);

        await server.OnTheTickAsync(() => Of(server, "Guerreiro1").Restart.HereAllowed.Should().BeFalse("no restart on the spot there"));
        await server.OnTheTickAsync(() => Of(server, "Guerreiro1").Revive(town: true));
        await server.FollowWarpAsync("guerreiro1", one, "Guerreiro1", ct);
        await server.WaitOnTheTickAsync(() => Of(server, "Guerreiro1").Map!.Name == TestServer.MapName, "home", ct);
        await GoInAsync(server, one, "Guerreiro1", npc, ct); // the gate is still shut

        // logging out dead there is a fall too: home at the next login
        await server.OnTheTickAsync(() => Of(server, "Guerreiro1").Die());
        await one.DisposeAsync();
        var (again, _) = await server.EnterGameAsync("guerreiro1", "Guerreiro1", ct);
        await using var back = again;
        await server.OnTheTickAsync(() =>
        {
            Of(server, "Guerreiro1").Map!.Name.Should().Be(TestServer.MapName);
            Of(server, "Guerreiro1").Dead.Should().BeFalse();
        });
    }

    [Fact]
    public async Task AGateStillShutAtTheAccessTime_PutsItsKingdomOutAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new Clock();
        await using var server = await StartAsync(clock: clock);
        await using var staff = await OpenAsync(server, ct);
        await using var red = await EnterAsync(server, "Guerreiro1", ct);
        await using var yellow = await EnterAsync(server, "Guerreiro2", ct, kingdom: EEmpire.CHUNJO);
        await using var blue = await EnterAsync(server, "Guerreiro3", ct, kingdom: EEmpire.JINNO);
        var npc = await AdministratorAsync(server, "Guerreiro1", ct);
        await GoInAsync(server, red, "Guerreiro1", npc, ct);
        await GoInAsync(server, yellow, "Guerreiro2", npc, ct);
        await GoInAsync(server, blue, "Guerreiro3", npc, ct);
        await server.WaitOnTheTickAsync(() => War(server).Current!.Grounds.Count == 3, "the grounds", ct);
        await server.OnTheTickAsync(() => War(server).OpenGate(War(server).Current!.Grounds[EEmpire.JINNO]));
        await KillBossAsync(server, "Guerreiro1", EEmpire.SHINSOO, ct);
        await GiveToSealAsync(server, red, "Guerreiro1", EEmpire.SHINSOO, ct);
        await server.FollowWarpAsync("guerreiro1", red, "Guerreiro1", ct);
        await server.FollowWarpAsync("guerreiro3", blue, "Guerreiro3", ct); // two kingdoms must be left, or the war is called off

        clock.Advance(TimeSpan.FromMinutes(16));
        await server.FollowWarpAsync("guerreiro2", yellow, "Guerreiro2", ct);
        await server.WaitOnTheTickAsync(() => Of(server, "Guerreiro2").Map!.Name == TestServer.MapName, "its kingdom is out", ct);
        await server.OnTheTickAsync(() =>
        {
            var run = War(server).Current!;
            run.Grounds[EEmpire.CHUNJO].Out.Should().BeTrue();
            run.Grounds[EEmpire.SHINSOO].Out.Should().BeFalse();
            Of(server, "Guerreiro1").Map.Should().BeSameAs(run.Land);
        });
        await AskAsync(yellow, npc, ct);
        await SaidAsync(yellow, Pt(Texts.KingdomWar.KingdomOut), ct);
    }

    [Fact]
    public async Task TheKeyComesBackToTheBoss_DroppedLoggedOutExpiredOrKeptTooLongAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new Clock();
        await using var server = await StartAsync(clock: clock, keyHold: 180);
        await using var staff = await OpenAsync(server, ct);
        await using var one = await EnterAsync(server, "Guerreiro1", ct);
        var two = await EnterAsync(server, "Guerreiro2", ct);
        var npc = await AdministratorAsync(server, "Guerreiro1", ct);
        await GoInAsync(server, one, "Guerreiro1", npc, ct);
        await GoInAsync(server, two, "Guerreiro2", npc, ct);
        await KillBossAsync(server, "Guerreiro1", EEmpire.SHINSOO, ct);
        await server.WaitOnTheTickAsync(() => Key(server, "Guerreiro1") is not null, "the key", ct);

        // dropped by hand
        var key = await server.ReadAsync(() => Key(server, "Guerreiro1")!);
        await one.SendAsync(new ItemDrop { Window = key.Window, Position = key.Position, Count = 1 }, ct);
        await server.WaitOnTheTickAsync(() => KeysDown(server, EEmpire.SHINSOO).Count == 1, "dropped", ct);

        // taken and dropped in one tick: it lies there again at once
        await server.OnTheTickAsync(async () =>
        {
            var player = Of(server, "Guerreiro2");
            await player.PickupAsync(KeysDown(server, EEmpire.SHINSOO)[0]);
            await player.DropItemAsync(player.Keys!.Keys.Single(), 1);
            KeysDown(server, EEmpire.SHINSOO).Count(g => g.Map is not null).Should().BeGreaterThan(0);
        });
        await server.WaitOnTheTickAsync(() => KeysDown(server, EEmpire.SHINSOO).Count == 1, "laid again", ct);

        // its time on the ground runs out: another lies there
        var gone = await server.ReadAsync(() => KeysDown(server, EEmpire.SHINSOO)[0]);
        await server.OnTheTickAsync(() => War(server).Current!.Grounds[EEmpire.SHINSOO].Copy.DespawnEntity(gone));
        await server.WaitOnTheTickAsync(() => KeysDown(server, EEmpire.SHINSOO) is [var now] && now != gone, "another", ct);

        // a logout with it in the bag
        await server.OnTheTickAsync(async () => await Of(server, "Guerreiro2").PickupAsync(KeysDown(server, EEmpire.SHINSOO)[0]));
        await two.DisposeAsync();
        await server.WaitOnTheTickAsync(() => KeysDown(server, EEmpire.SHINSOO).Count == 1, "the key back", ct);

        // kept too long: a warning, then it goes back, and he cannot take it for a while
        await server.OnTheTickAsync(async () => await Of(server, "Guerreiro1").PickupAsync(KeysDown(server, EEmpire.SHINSOO)[0]));
        clock.Advance(TimeSpan.FromSeconds(155));
        await SaidAsync(one, Pt(Texts.KingdomWar.KeyWarning, 30), ct);
        clock.Advance(TimeSpan.FromSeconds(30));
        await SaidAsync(one, Pt(Texts.KingdomWar.KeyBack), ct);
        await server.WaitOnTheTickAsync(() => KeysDown(server, EEmpire.SHINSOO).Count == 1 && Key(server, "Guerreiro1") is null, "back at the boss", ct);
        await server.OnTheTickAsync(async () =>
        {
            await Of(server, "Guerreiro1").PickupAsync(KeysDown(server, EEmpire.SHINSOO)[0]);
            Key(server, "Guerreiro1").Should().BeNull();
        });
        await SaidAsync(one, Pt(Texts.KingdomWar.KeyNotYet), ct);
        clock.Advance(TimeSpan.FromSeconds(181));
        await server.OnTheTickAsync(async () =>
        {
            await Of(server, "Guerreiro1").PickupAsync(KeysDown(server, EEmpire.SHINSOO)[0]);
            Key(server, "Guerreiro1").Should().NotBeNull();
        });
    }

    [Fact]
    public async Task AfterThreeHoldsWithoutTheSeal_NobodyTakesTheKeyForAWhileAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new Clock();
        await using var server = await StartAsync(clock: clock, keyHold: 180);
        await using var staff = await OpenAsync(server, ct);
        await using var one = await EnterAsync(server, "Guerreiro1", ct);
        await using var two = await EnterAsync(server, "Guerreiro2", ct);
        var npc = await AdministratorAsync(server, "Guerreiro1", ct);
        await GoInAsync(server, one, "Guerreiro1", npc, ct);
        await GoInAsync(server, two, "Guerreiro2", npc, ct);
        await KillBossAsync(server, "Guerreiro1", EEmpire.SHINSOO, ct);
        await server.WaitOnTheTickAsync(() => Key(server, "Guerreiro1") is not null, "the key", ct);

        async Task PickAsync(string name)
        {
            await server.WaitOnTheTickAsync(() => KeysDown(server, EEmpire.SHINSOO).Count == 1, "the key at the boss", ct);
            await server.OnTheTickAsync(async () => await Of(server, name).PickupAsync(KeysDown(server, EEmpire.SHINSOO)[0]));
        }

        foreach (var (name, next) in new[] { ("Guerreiro1", "Guerreiro2"), ("Guerreiro2", "Guerreiro1"), ("Guerreiro1", "Guerreiro2") })
        {
            await server.OnTheTickAsync(() => Key(server, name).Should().NotBeNull());
            clock.Advance(TimeSpan.FromSeconds(181));
            await server.WaitOnTheTickAsync(() => Key(server, name) is null, "gone back", ct);
            await PickAsync(next);
        }

        await server.OnTheTickAsync(() => Key(server, "Guerreiro2").Should().BeNull("the kingdom's three holds are used"));
        await SaidAsync(two, Pt(Texts.KingdomWar.KeyNotYet), ct);
        clock.Advance(TimeSpan.FromSeconds(181));
        await PickAsync("Guerreiro2");
        await server.OnTheTickAsync(() => Key(server, "Guerreiro2").Should().NotBeNull());
    }

    [Fact]
    public async Task WithNoLimitSet_TheKeyStaysInTheBagAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new Clock();
        await using var server = await StartAsync(clock: clock);
        await using var staff = await OpenAsync(server, ct);
        await using var red = await EnterAsync(server, "Guerreiro1", ct);
        var npc = await AdministratorAsync(server, "Guerreiro1", ct);
        await GoInAsync(server, red, "Guerreiro1", npc, ct);
        await KillBossAsync(server, "Guerreiro1", EEmpire.SHINSOO, ct);
        await server.WaitOnTheTickAsync(() => Key(server, "Guerreiro1") is not null, "the key", ct);

        await server.OnTheTickAsync(() =>
        {
            clock.Advance(TimeSpan.FromSeconds(155));
            War(server).Update();
            clock.Advance(TimeSpan.FromSeconds(60));
            War(server).Update();
            Key(server, "Guerreiro1").Should().NotBeNull();
        });

        // a line sent after it: had the warning gone out, it would have come first
        await server.OnTheTickAsync(() => War(server).Close());
        var (warning, later) = (Pt(Texts.KingdomWar.KeyWarning, 30), Pt(Texts.KingdomWar.SignUpClosed));
        var first = await red.WaitForAsync<ChatOutcoming>(m => m.Message == warning || m.Message == later, Timeout, ct);
        first.Message.Should().Be(later);
    }

    [Fact]
    public async Task TheKeyOnTheSealInTheTickTheAccessTimeEnds_OpensTheGateAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new Clock();
        await using var server = await StartAsync(clock: clock);
        await using var staff = await OpenAsync(server, ct);
        await using var red = await EnterAsync(server, "Guerreiro1", ct);
        var npc = await AdministratorAsync(server, "Guerreiro1", ct);
        await GoInAsync(server, red, "Guerreiro1", npc, ct);
        await KillBossAsync(server, "Guerreiro1", EEmpire.SHINSOO, ct);
        await server.WaitOnTheTickAsync(() => Key(server, "Guerreiro1") is not null && War(server).Current!.Grounds.Count == 3, "the key", ct);

        await server.OnTheTickAsync(() =>
        {
            var ground = War(server).Current!.Grounds[EEmpire.SHINSOO];
            var player = Of(server, "Guerreiro1");
            var run = War(server).Current!;
            clock.Advance(TimeSpan.FromMinutes(16));
            ground.GiveKey(player, ground.Seal!, player.Keys!.Keys.Single());
            War(server).Update();
            ground.Out.Should().BeFalse();
            run.Grounds[EEmpire.CHUNJO].Out.Should().BeTrue();
            War(server).Current.Should().BeNull("one kingdom is left to fight: the war is called off");
        });
    }

    [Fact]
    public async Task AStopSendsAtMostTwentyHomeATickAsync()
    {
        await using var server = await StartAsync();
        await server.OnTheTickAsync(() =>
        {
            var war = War(server);
            war.Open().Should().BeNull();
            var run = war.Current!;
            var world = (World)server.World;
            var ground = run.Grounds[EEmpire.SHINSOO].Copy;
            var at = ((int)ground.Position.X + 10_000, (int)ground.Position.Y + 10_000);
            for (var pid = 1000u; pid < 1021; pid++)
            {
                run.Fighters[Guid.NewGuid()] = new Pallasite.Game.KingdomWar.KingdomWarService.Fighter(pid, EEmpire.SHINSOO);
                world.Enter(pid, ground, at, at).Should().NotBeNull();
            }

            war.Stop().Should().BeNull();
            war.Update();
            Enumerable.Range(1000, 21).Count(pid => world.PlaceOf((uint)pid) is not null).Should().Be(1);
            ground.Closing.Should().BeFalse("one is still to go");
            war.Update();
            Enumerable.Range(1000, 21).Count(pid => world.PlaceOf((uint)pid) is not null).Should().Be(0);
        });
    }

    [Fact]
    public async Task AGroundWithNoMonstersListed_HasItsMapsRegen_OneGroundATickAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        // three groups of a leader and two on one line, and a line with a time of 0, which never appears
        await using var server = await StartAsync(regen: $"g\t100\t100\t2\t2\t0\t0\t5s\t100\t3\t900\nm\t200\t200\t2\t2\t0\t0\t0s\t100\t5\t{TestServer.WildDog}\n");
        await using var early = await EnterAsync(server, "Guerreiro1", ct, kingdom: EEmpire.CHUNJO);
        await server.OnTheTickAsync(() =>
        {
            War(server).Open().Should().BeNull();
            War(server).Current!.Grounds.Keys.Should().Equal(EEmpire.SHINSOO);
            War(server).Enter(Of(server, "Guerreiro1"));
            War(server).Current!.Fighters.Should().BeEmpty("his ground is not open yet");
        });
        await SaidAsync(early, Pt(Texts.KingdomWar.StillOpening), ct);
        await server.WaitOnTheTickAsync(() => War(server).Current!.Grounds.Count == 3 &&
            War(server).Current!.Grounds.Values.All(g => g.Copy.Entities.OfType<MonsterEntity>().Count() == 11),
            "three groups of three of the regen file, the boss and the seal on each ground", ct);

        // and they come back, as on a map of the world
        await server.OnTheTickAsync(() =>
        {
            var copy = War(server).Current!.Grounds[EEmpire.SHINSOO].Copy;
            copy.SpawnPoints.Should().ContainSingle();
            copy.UsesClassicClock(copy.SpawnPoints[0]).Should().Be(server.Services.GetRequiredService<IOptions<GameOptions>>().Value.Respawn.Classic);
        });
    }
}
