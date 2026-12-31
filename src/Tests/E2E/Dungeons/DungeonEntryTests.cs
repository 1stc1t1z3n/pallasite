using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Combat;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Packets;
using Pallasite.API.Packets.Party;
using Pallasite.API.Packets.Quest;
using Pallasite.Game;
using Pallasite.Game.Persistence;
using Pallasite.Game.World;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>DG-03b: the guard, the entry with a party, two copies at the same coordinates, a lost connection, and the way out</summary>
public sealed class DungeonEntryTests
{
    private static readonly TimeSpan Timeout = HeadlessClient.DefaultTimeout;

    // the corner of the map is (409600, 896000); the file counts in units of 100 from it, as /goto does
    private const int ENTRY_X = 409600 + 800 * 100, ENTRY_Y = 896000 + 800 * 100;
    private const int EXIT_X = 409600 + 654 * 100, EXIT_Y = 896000 + 701 * 100;

    private const string File = """
        {
          // the one dungeon of the tests: the guard is the Wild Dog of the seed, made an NPC (TestServer.SpawnGuard)
          "id": "test_cave", "map": "metin2_map_a1",
          "entry": { "npc": 101, "minLevel": 1, "maxLevel": 100, "minPlayers": 1, "maxPlayers": 8, "x": 800, "y": 800 },
          "exit": { "map": "metin2_map_a1", "x": 654, "y": 701 },
          "timeLimitSeconds": 600
        }
        """;

    private static TestServer NewServer(string file = File) => new()
    {
        Dungeons = new Dictionary<string, string> { ["test_cave.json"] = file },
        GameSettings = o => (o.Dungeons.EntryEverySeconds, o.Portals.WarpSeconds) = (0, 0), // the guard asks the travel wait too: a bot that has just come in may use it
    };

    [Fact]
    public async Task TheEntryIntoACopy_GivesTheProtectionOfAnyEntryAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer
        {
            Dungeons = new Dictionary<string, string> { ["test_cave.json"] = File },
            GameSettings = o => (o.Dungeons.EntryEverySeconds, o.Portals.WarpSeconds, o.Restart.EntryProtectSeconds) = (0, 0, 5),
        };
        await server.InitializeAsync();
        var guard = server.SpawnGuard(101, TestServer.StartX + 300, TestServer.StartY);
        var (a, _) = await server.EnterGameAsync("abrigo1", "Abrigo1", ct);
        await using var _a = a;
        await WaitForTheGuardAsync(server, "Abrigo1", guard, ct);
        await server.OnTheTickAsync(() => ((PlayerEntity)server.Player("Abrigo1")).EndReviveProtection()); // the one of the login is spent

        await a.SendAsync(new ClickNpc { Vid = guard.Vid }, ct);
        await server.FollowWarpAsync("abrigo1", a, "Abrigo1", ct);

        await server.OnTheTickAsync(() =>
        {
            var player = (PlayerEntity)server.Player("Abrigo1");
            player.CopyPlace.Should().NotBeNull("he is in the copy");
            player.ReviveProtected.Should().BeTrue();
        });
    }

    [Fact]
    public async Task ACharacterSavedOnTheBaseMapOfADungeon_LogsInAtItsExitAsync()
    {
        const string Base = "metin2_map_base";
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer
        {
            Dungeons = new Dictionary<string, string>
            {
                ["base.json"] = File.Replace("\"id\": \"test_cave\", \"map\": \"metin2_map_a1\"", $"\"id\": \"test_cave\", \"map\": \"{Base}\"").Replace("\"entry\": {", "\"entry\": { \"map\": \"metin2_map_a1\","),
            },
            MoreMaps = [$"{Base} 0 0 4 4"],
            GameSettings = o => (o.Dungeons.EntryEverySeconds, o.Portals.WarpSeconds) = (0, 0), // the guard asks the travel wait too: a bot that has just come in may use it
        };
        await server.InitializeAsync();
        var (first, _) = await server.EnterGameAsync("base1", "Base1", ct);
        await first.DisposeAsync();
        await server.WaitForTheSessionToEndAsync("base1", ct);
        using (var scope = server.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<GameDbContext>().Players.Where(p => p.Name == "Base1")
                .ExecuteUpdateAsync(s => s.SetProperty(p => p.PositionX, 50_000).SetProperty(p => p.PositionY, 50_000), ct); // on the base map
        }

        var (again, _) = await server.EnterGameAsync("base1", "Base1", ct);
        await using var _a = again;

        var player = (PlayerEntity)server.Player("Base1");
        await server.OnTheTickAsync(() => (player.PositionX, player.PositionY).Should().Be((EXIT_X, EXIT_Y), "the exit of the dungeon, not the base map where he was saved"));
        player.SpawnedOn!.Name.Should().Be("metin2_map_a1");
    }

    [Fact]
    public async Task TheQuestionAndTheAnnouncements_AreRead_OneInPortugueseAndOneInEnglishAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var file = File.Replace("\"timeLimitSeconds\": 600", """
            "name": { "pt": "A Gruta", "en": "The Grotto" },
            "phases": [ { "at": { "x": 800, "y": 800 }, "say": { "pt": "Avancem!", "en": "Move on!" }, "spawn": [ { "monster": 101, "x": 800, "y": 800 } ], "until": { "killed": "all" } } ],
            "timeLimitSeconds": 600
            """);
        await using var server = NewServer(file);
        await server.InitializeAsync();
        var guard = server.SpawnGuard(101, TestServer.StartX + 300, TestServer.StartY);
        var (a, _) = await server.EnterGameAsync("nome1", "Nome1", ct);
        await using var _a = a;
        var (b, _) = await server.EnterGameAsync("nome2", "Nome2", ct);
        await using var _b = b;
        await b.ChatAsync("/language en", ct);
        await b.WaitForAsync<ChatOutcoming>(m => m.Message == "Language: English.", Timeout, ct);
        await WaitForTheGuardAsync(server, "Nome1", guard, ct);
        await JoinAsync(a, server.Player("Nome1"), b, server.Player("Nome2"), ct);

        await a.SendAsync(new ClickNpc { Vid = guard.Vid }, ct);
        var question = await b.WaitForAsync<QuestScript>(_ => true, Timeout, ct);
        question.Source.Should().Contain("The Grotto").And.NotContain("test_cave", "the name of the dungeon in his language, not its id");
        await b.SendAsync(new QuestAnswer { Answer = 0 }, ct);
        await Task.WhenAll(server.FollowWarpAsync("nome1", a, "Nome1", ct), server.FollowWarpAsync("nome2", b, "Nome2", ct));

        await a.WaitForAsync<ChatOutcoming>(m => m.MessageType == ChatMessageType.NOTICE && m.Message == "Avancem!", Timeout, ct);
        await b.WaitForAsync<ChatOutcoming>(m => m.MessageType == ChatMessageType.NOTICE && m.Message == "Move on!", Timeout, ct);
    }

    [Fact]
    public async Task TwoPartiesEnterTheirOwnCopies_AtTheSameCoordinates_OneComesBackAfterALostConnection_AllLeaveAtTheExitAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = NewServer();
        await server.InitializeAsync();
        var guard = server.SpawnGuard(101, TestServer.StartX + 300, TestServer.StartY);

        var (a, _) = await server.EnterGameAsync("masmorra1", "Masmorra1", ct);
        await using var _a = a;
        var (b, _) = await server.EnterGameAsync("masmorra2", "Masmorra2", ct);
        await using var _b = b;
        var (c, _) = await server.EnterGameAsync("masmorra3", "Masmorra3", ct);
        await using var _c = c;
        var (d, _) = await server.EnterGameAsync("masmorra4", "Masmorra4", ct);
        await using var _d = d;
        await TestServer.WaitUntilAsync(async () =>
        {
            var seen = false;
            await server.OnTheTickAsync(() => seen = server.Player("Masmorra1").Map?.GetEntity(guard.Vid) is not null);
            return seen;
        }, "the guard on the map", ct);
        await JoinAsync(a, server.Player("Masmorra1"), b, server.Player("Masmorra2"), ct);
        await JoinAsync(c, server.Player("Masmorra3"), d, server.Player("Masmorra4"), ct);

        // the first party: the leader talks to the guard and both go in together
        await a.SendAsync(new ClickNpc { Vid = guard.Vid }, ct);
        await b.WaitForAsync<QuestScript>(_ => true, Timeout, ct); // the member is asked, and says yes
        await b.SendAsync(new QuestAnswer { Answer = 0 }, ct);
        await Task.WhenAll(server.FollowWarpAsync("masmorra1", a, "Masmorra1", ct), server.FollowWarpAsync("masmorra2", b, "Masmorra2", ct));
        var (pa, pb) = ((PlayerEntity)server.Player("Masmorra1"), (PlayerEntity)server.Player("Masmorra2"));
        pa.SpawnedOn.Should().BeSameAs(pb.SpawnedOn);
        var first = (Map)pa.SpawnedOn!;
        first.IsCopy.Should().BeTrue();
        // the members are put one or two paces apart: the first of them stands on the entry
        var firstOne = new[] { pa, pb }.Single(p => p.CopyPlace!.Slot == 0);
        await server.OnTheTickAsync(() => (firstOne.PositionX, firstOne.PositionY).Should().Be((ENTRY_X, ENTRY_Y), "the client was told the entry, not the exit the row has"));
        await server.OnTheTickAsync(() => (pa.PositionX, pa.PositionY).Should().NotBe((pb.PositionX, pb.PositionY), "not both on one point"));
        await a.WaitForAsync<SpawnCharacter>(s => s.Vid == pb.Vid, Timeout, ct);
        await b.WaitForAsync<SpawnCharacter>(s => s.Vid == pa.Vid, Timeout, ct);
        var row = await RowAsync(server, pa, ct);
        (row.PositionX, row.PositionY).Should().Be((EXIT_X, EXIT_Y), "the database has the exit");

        // the second party: its own copy at the same coordinates, and neither sees the other
        await c.SendAsync(new ClickNpc { Vid = guard.Vid }, ct);
        await d.WaitForAsync<QuestScript>(_ => true, Timeout, ct);
        await d.SendAsync(new QuestAnswer { Answer = 0 }, ct);
        await Task.WhenAll(server.FollowWarpAsync("masmorra3", c, "Masmorra3", ct), server.FollowWarpAsync("masmorra4", d, "Masmorra4", ct));
        var (pc, pd) = ((PlayerEntity)server.Player("Masmorra3"), (PlayerEntity)server.Player("Masmorra4"));
        pc.SpawnedOn.Should().BeSameAs(pd.SpawnedOn);
        pc.SpawnedOn.Should().NotBeSameAs(first);
        var secondOne = new[] { pc, pd }.Single(p => p.CopyPlace!.Slot == 0);
        await server.OnTheTickAsync(() => (secondOne.PositionX, secondOne.PositionY).Should().Be((firstOne.PositionX, firstOne.PositionY), "the same coordinates"));
        await c.WaitForAsync<SpawnCharacter>(s => s.Vid == pd.Vid, Timeout, ct);
        await a.SyncAsync(ct);
        a.TryTake<SpawnCharacter>(s => s.Vid == pc.Vid || s.Vid == pd.Vid, out _).Should().BeFalse("another copy: no packet of it reaches this one");
        var elsewhere = false;
        await server.OnTheTickAsync(() => elsewhere = first.Entities.Any(e => e == pc || e == pd));
        elsewhere.Should().BeFalse();

        // one loses the connection and comes back in: the copy is still there, at the entry
        await b.DisposeAsync();
        await server.WaitForTheSessionToEndAsync("masmorra2", ct);
        var (b2, _) = await server.EnterGameAsync("masmorra2", "Masmorra2", ct);
        await using var _b2 = b2;
        pb = (PlayerEntity)server.Player("Masmorra2");
        pb.SpawnedOn.Should().BeSameAs(first);
        await server.OnTheTickAsync(() => (pb.PositionX, pb.PositionY).Should().Be(Pallasite.Game.Dungeons.DungeonManager.Spread(first, (ENTRY_X, ENTRY_Y), pb.CopyPlace!.Slot), "back at the place of his slot"));
        await a.WaitForAsync<SpawnCharacter>(s => s.Vid == pb.Vid, Timeout, ct);

        // the way out: one by the leave of the staff, the others when their copy closes
        await server.OnTheTickAsync(() => pa.LeaveCopy()).WaitAsync(Timeout, ct);
        await server.FollowWarpAsync("masmorra1", a, "Masmorra1", ct);
        pa = (PlayerEntity)server.Player("Masmorra1");
        await server.OnTheTickAsync(() => (pa.PositionX, pa.PositionY).Should().Be((EXIT_X, EXIT_Y)));
        pa.SpawnedOn.Should().BeSameAs(server.World.GetMapByName(TestServer.MapName));
        pa.CopyPlace.Should().BeNull();

        await server.OnTheTickAsync(() =>
        {
            first.Closing = true; // what is left of the first copy: the one that came back
            ((Map)pc.SpawnedOn!).Closing = true;
        });
        await Task.WhenAll(server.FollowWarpAsync("masmorra2", b2, "Masmorra2", ct), server.FollowWarpAsync("masmorra3", c, "Masmorra3", ct),
            server.FollowWarpAsync("masmorra4", d, "Masmorra4", ct));
        foreach (var name in new[] { "Masmorra2", "Masmorra3", "Masmorra4" })
        {
            var p = (PlayerEntity)server.Player(name);
            p.PositionX.Should().BeInRange(EXIT_X - 200, EXIT_X + 200, name + " at the exit, one or two paces from the others");
            p.PositionY.Should().BeInRange(EXIT_Y - 200, EXIT_Y + 200, name);
            p.SpawnedOn.Should().BeSameAs(server.World.GetMapByName(TestServer.MapName), name);
        }

        await TestServer.WaitUntilAsync(async () =>
        {
            var copies = -1;
            await server.OnTheTickAsync(() => copies = ((Pallasite.Game.World.World)server.World).Copies.Count);
            return copies == 0;
        }, "the copies gone", ct);
        ((Pallasite.Game.World.World)server.World).PlaceCount.Should().Be(0);
        foreach (var name in new[] { "Masmorra1", "Masmorra2", "Masmorra3", "Masmorra4" })
        {
            var saved = await RowAsync(server, (PlayerEntity)server.Player(name), ct);
            saved.PositionX.Should().BeInRange(EXIT_X - 200, EXIT_X + 200, name); // one or two paces from the others
            saved.PositionY.Should().BeInRange(EXIT_Y - 200, EXIT_Y + 200, name);
        }
    }

    [Fact]
    public async Task TwoLoginsOfOneCharacterAtOnce_WhileItHasAPlace_LeaveOneEntityAndOnePlaceInTheCopyAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = NewServer();
        await server.InitializeAsync();
        var guard = server.SpawnGuard(101, TestServer.StartX + 300, TestServer.StartY);
        var (a, _) = await server.EnterGameAsync("dupla1", "Dupla1", ct);
        await TestServer.WaitUntilAsync(async () =>
        {
            var seen = false;
            await server.OnTheTickAsync(() => seen = server.Player("Dupla1").Map?.GetEntity(guard.Vid) is not null);
            return seen;
        }, "the guard on the map", ct);
        await a.SendAsync(new ClickNpc { Vid = guard.Vid }, ct);
        await server.FollowWarpAsync("dupla1", a, "Dupla1", ct);
        var copy = (Map)((PlayerEntity)server.Player("Dupla1")).SpawnedOn!;
        copy.IsCopy.Should().BeTrue();
        await a.DisposeAsync();
        await server.WaitForTheSessionToEndAsync("dupla1", ct);

        // two logins at once: the single session lets one in at most, and either way there is one entity and one place
        var logins = await Task.WhenAll(LoginAsync(), LoginAsync());
        await using var _1 = logins[0].Bot;
        await using var _2 = logins[1].Bot;
        logins.Count(l => l.Bot is not null).Should().BeGreaterThanOrEqualTo(1);
        await TestServer.WaitUntilAsync(async () =>
        {
            var found = -1;
            await server.OnTheTickAsync(() => found = server.World.GetPlayer("Dupla1") is null ? 0 : 1);
            return found == 1;
        }, "the character in the world", ct);
        var after = (PlayerEntity)server.Player("Dupla1");
        after.SpawnedOn.Should().BeSameAs(copy, "the place brought it back to the copy");
        ((Pallasite.Game.World.World)server.World).PlaceCount.Should().Be(1);
        var entities = 0;
        await server.OnTheTickAsync(() => entities = copy.Entities.OfType<PlayerEntity>().Count(p => p.Name == "Dupla1"));
        entities.Should().Be(1);

        async Task<(HeadlessClient? Bot, Exception? Error)> LoginAsync()
        {
            try
            {
                return ((await server.EnterGameAsync("dupla1", "Dupla1", ct)).Item1, null);
            }
            catch (Exception e) when (e is InvalidOperationException or TimeoutException or IOException)
            {
                return (null, e); // refused: the account is in
            }
        }
    }

    /// <summary>A copy with a share of the loss of its own, closing over a dead character: he pays that share, not the open world's, once</summary>
    [Fact]
    public async Task KilledInACopy_AndSentOutDead_HePaysTheCopysShare_OnceAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer
        {
            Dungeons = new Dictionary<string, string> { ["test_cave.json"] = File.Replace("\"timeLimitSeconds\": 600", "\"deathLossPercent\": 50, \"timeLimitSeconds\": 600") },
            GameSettings = o => (o.Portals.WarpSeconds, o.Death.OneIn, o.Death.MinLevel, o.Death.SharePercent) = (0, 1, 1, 10),
        };
        await server.InitializeAsync();
        var guard = server.SpawnGuard(101, TestServer.StartX + 300, TestServer.StartY);
        var (a, _) = await server.EnterGameAsync("masmorra9", "Masmorra9", ct);
        await using var _a = a;
        await WaitForTheGuardAsync(server, "Masmorra9", guard, ct);
        await a.SendAsync(new ClickNpc { Vid = guard.Vid }, ct);
        await server.FollowWarpAsync("masmorra9", a, "Masmorra9", ct);
        var player = (PlayerEntity)server.Player("Masmorra9");
        var (copy, _) = await server.RunOfAsync(player);
        var dog = server.SpawnMonster(TestServer.WildDog, TestServer.StartX, TestServer.StartY); // only the hand that strikes: it need not be near
        uint needed = 0;
        await server.OnTheTickAsync(() =>
        {
            player.Player.Level = 4; // the seed table has five levels
            player.Player.Experience = 1_000;
            needed = player.GetPoint(EPoint.NEEDED_EXPERIENCE);
            player.Damage(dog, EDamageType.NORMAL, 1_000_000);
            player.Dead.Should().BeTrue();
            copy.Closing = true; // the end of the copy: its own way out, which stands nobody up
        });
        var whole = (long)needed * 10 / 100;
        var left = 1_000 - (uint)(whole / 2);
        whole.Should().BeGreaterThan(1, "half of the loss is another number than the whole");

        await server.FollowWarpAsync("masmorra9", a, "Masmorra9", ct);

        var arrived = (PlayerEntity)server.Player("Masmorra9");
        await server.OnTheTickAsync(() =>
        {
            (arrived.Dead, arrived.CopyPlace, arrived.PositionX, arrived.PositionY).Should().Be((false, null, EXIT_X, EXIT_Y));
            arrived.GetPoint(EPoint.EXPERIENCE).Should().Be(left);
        });
        await a.DisposeAsync();
        await server.WaitForTheSessionToEndAsync("masmorra9", ct);
        var (again, _) = await server.EnterGameAsync("masmorra9", "Masmorra9", ct);
        await using var _again = again;
        await server.OnTheTickAsync(() => server.Player("Masmorra9").GetPoint(EPoint.EXPERIENCE).Should().Be(left));
    }

    [Fact]
    public async Task ACopyHasALongestLife_IsToldOnEntering_WarnsBeforeItEnds_SendsEverybodyOut_AndTheSameAccountWaitsAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer
        {
            Dungeons = new Dictionary<string, string> { ["test_cave.json"] = File.Replace("\"timeLimitSeconds\": 600", "\"timeLimitSeconds\": 10") },
            GameSettings = o => o.Portals.WarpSeconds = 0,
        };
        await server.InitializeAsync();
        var guard = server.SpawnGuard(101, TestServer.StartX + 300, TestServer.StartY);
        var (a, _) = await server.EnterGameAsync("masmorra5", "Masmorra5", ct);
        await using var _a = a;
        await WaitForTheGuardAsync(server, "Masmorra5", guard, ct);

        await a.SendAsync(new ClickNpc { Vid = guard.Vid }, ct);
        await server.FollowWarpAsync("masmorra5", a, "Masmorra5", ct);
        await a.WaitForAsync<ChatOutcoming>(c => c.Message == Texts.Dungeons.GroundLost.Format(Language.Pt), Timeout, ct);
        await a.WaitForAsync<ChatOutcoming>(c => c.Message.StartsWith("Esta cópia fecha em", StringComparison.Ordinal), Timeout, ct);
        await server.FollowWarpAsync("masmorra5", a, "Masmorra5", ct, TimeSpan.FromSeconds(60)); // the end of its life (the server's clock: no race with the default wait)
        var player = (PlayerEntity)server.Player("Masmorra5");
        await server.OnTheTickAsync(() => (player.PositionX, player.PositionY).Should().Be((EXIT_X, EXIT_Y)));

        // the same account again, too soon: nothing is made
        await a.SendAsync(new ClickNpc { Vid = guard.Vid }, ct);
        await a.WaitForAsync<ChatOutcoming>(c => c.Message.StartsWith("Espera ", StringComparison.Ordinal), Timeout, ct);
        player.SpawnedOn!.Should().BeSameAs(server.World.GetMapByName(TestServer.MapName));
    }

    [Fact]
    public async Task AStaffWarpOutOfACopy_EndsThePlace_AndTheRowHasWhereItWentAsync()
    {
        const int x = TestServer.StartX + 3000, y = TestServer.StartY + 2000;
        var ct = TestContext.Current.CancellationToken;
        await using var server = NewServer();
        await server.InitializeAsync();
        var guard = server.SpawnGuard(101, TestServer.StartX + 300, TestServer.StartY);
        var (a, _) = await server.EnterGameAsync("masmorra6", "Masmorra6", ct);
        await using var _a = a;
        await WaitForTheGuardAsync(server, "Masmorra6", guard, ct);
        await a.SendAsync(new ClickNpc { Vid = guard.Vid }, ct);
        await server.FollowWarpAsync("masmorra6", a, "Masmorra6", ct);
        var player = (PlayerEntity)server.Player("Masmorra6");
        var world = (Pallasite.Game.World.World)server.World;
        player.CopyPlace.Should().NotBeNull();

        await server.OnTheTickAsync(() => player.Teleport(x, y));
        await server.FollowWarpAsync("masmorra6", a, "Masmorra6", ct);

        player = (PlayerEntity)server.Player("Masmorra6");
        await server.OnTheTickAsync(() => (player.PositionX, player.PositionY).Should().Be((x, y)));
        player.CopyPlace.Should().BeNull();
        var places = -1;
        await server.OnTheTickAsync(() => places = world.PlaceCount);
        places.Should().Be(0, "any warp that is not the way in ends the place");
        var row = await RowAsync(server, player, ct);
        (row.PositionX, row.PositionY).Should().Be((x, y));
    }

    [Fact]
    public async Task TheGuard_IsTalkedToOnlyFromNear_AndOnlyWhenItIsAnNpcAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = NewServer();
        await server.InitializeAsync();
        var guard = server.SpawnGuard(101, TestServer.StartX + 4000, TestServer.StartY); // too far from where the player stands
        var dog = server.SpawnMonster(101, TestServer.StartX + 200, TestServer.StartY); // the same vnum, a monster: no guard
        var (a, _) = await server.EnterGameAsync("masmorra7", "Masmorra7", ct);
        await using var _a = a;
        await WaitForTheGuardAsync(server, "Masmorra7", guard, ct);
        await WaitForTheGuardAsync(server, "Masmorra7", dog, ct);
        var player = (PlayerEntity)server.Player("Masmorra7");
        var world = (Pallasite.Game.World.World)server.World;

        await a.SendAsync(new ClickNpc { Vid = dog.Vid }, ct);
        await a.SendAsync(new ClickNpc { Vid = guard.Vid }, ct);
        await a.WaitForAsync<ChatOutcoming>(c => c.Message == Texts.Dungeons.GuardFar.Format(Language.Pt), Timeout, ct);

        var copies = -1;
        await server.OnTheTickAsync(() => copies = world.Copies.Count);
        copies.Should().Be(0, "a monster is no guard, and the guard is too far");
        player.CopyPlace.Should().BeNull();
    }

    [Fact]
    public async Task AMemberWhoRefuses_StopsTheEntry_NobodyGoesIn_AndTheLeaderWaitsAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = NewServer();
        await server.InitializeAsync();
        var guard = server.SpawnGuard(101, TestServer.StartX + 300, TestServer.StartY);
        var (a, _) = await server.EnterGameAsync("recusa1", "Recusa1", ct);
        await using var _a = a;
        var (b, _) = await server.EnterGameAsync("recusa2", "Recusa2", ct);
        await using var _b = b;
        await TestServer.WaitUntilAsync(async () =>
        {
            var seen = false;
            await server.OnTheTickAsync(() => seen = server.Player("Recusa1").Map?.GetEntity(guard.Vid) is not null);
            return seen;
        }, "the guard on the map", ct);
        await JoinAsync(a, server.Player("Recusa1"), b, server.Player("Recusa2"), ct);

        await a.SendAsync(new ClickNpc { Vid = guard.Vid }, ct);
        await b.WaitForAsync<QuestScript>(_ => true, Timeout, ct);
        await b.SendAsync(new QuestAnswer { Answer = 1 }, ct);
        await a.WaitForAsync<ChatOutcoming>(c => c.Message.Contains("Recusa2"), Timeout, ct);

        var inCopy = true;
        await server.OnTheTickAsync(() => inCopy = ((PlayerEntity)server.Player("Recusa1")).SpawnedOn is Map { IsCopy: true });
        inCopy.Should().BeFalse("nobody went in");
    }

    [Fact]
    public async Task TwoMembersSayYesAndOneNo_NobodyGoesIn_AndTheLeaderIsToldWhoRefusedAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = NewServer();
        await server.InitializeAsync();
        var guard = server.SpawnGuard(101, TestServer.StartX + 300, TestServer.StartY);
        var names = new[] { "Quatro1", "Quatro2", "Quatro3", "Quatro4" };
        var bots = new List<HeadlessClient>();
        try
        {
            foreach (var name in names)
            {
                var (bot, _) = await server.EnterGameAsync(name.ToLowerInvariant(), name, ct);
                bots.Add(bot);
            }

            await WaitForTheGuardAsync(server, names[0], guard, ct);
            for (var i = 1; i < 4; i++) await JoinAsync(bots[0], server.Player(names[0]), bots[i], server.Player(names[i]), ct);

            await bots[0].SendAsync(new ClickNpc { Vid = guard.Vid }, ct);
            var pages = await Task.WhenAll(bots.Skip(1).Select(b => b.ReadQuestAsync(Timeout, ct)));
            pages.Should().OnlyContain(p => p.Choices.Count == 2, "each member is asked and may say yes or no");
            await bots[1].AnswerQuestAsync(0, ct);
            await bots[2].AnswerQuestAsync(0, ct);
            await bots[3].AnswerQuestAsync(1, ct);

            await bots[0].WaitForAsync<ChatOutcoming>(c => c.Message.Contains(names[3]), Timeout, ct);
            var inCopy = true;
            await server.OnTheTickAsync(() => inCopy = names.Any(n => ((PlayerEntity)server.Player(n)).SpawnedOn is Map { IsCopy: true }));
            inCopy.Should().BeFalse("one refusal stops them all");
        }
        finally
        {
            foreach (var bot in bots) await bot.DisposeAsync();
        }
    }

    private static async Task WaitForTheGuardAsync(TestServer server, string player, MonsterEntity guard, CancellationToken ct) =>
        await TestServer.WaitUntilAsync(async () =>
        {
            var seen = false;
            await server.OnTheTickAsync(() => seen = server.Player(player).Map?.GetEntity(guard.Vid) is not null);
            return seen;
        }, "the guard on the map", ct);

    private static async Task<Pallasite.Game.Persistence.Entities.Player> RowAsync(TestServer server, PlayerEntity player, CancellationToken ct)
    {
        await server.Services.GetRequiredService<WriteBehindQueue>().FlushAsync();
        await using var scope = server.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
        return await db.Players.AsNoTracking().SingleAsync(x => x.Id == player.Player.Id, ct);
    }

    private static async Task JoinAsync(HeadlessClient leader, Pallasite.API.Game.World.IPlayerEntity lead, HeadlessClient guest,
        Pallasite.API.Game.World.IPlayerEntity guestPlayer, CancellationToken ct)
    {
        await leader.SendAsync(new PartyInviteRequest { Vid = guestPlayer.Vid }, ct);
        await guest.WaitForAsync<PartyInvite>(p => p.LeaderVid == lead.Vid, Timeout, ct);
        await guest.SendAsync(new PartyInviteAnswer { LeaderVid = lead.Vid, Accept = 1 }, ct);
        await guest.WaitForAsync<PartyAdd>(p => p.Pid == lead.Player.Id, Timeout, ct);
        await leader.WaitForAsync<PartyLink>(p => p.Pid == guestPlayer.Player.Id, Timeout, ct);
    }
}
