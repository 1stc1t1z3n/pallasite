using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Features;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Packets;
using Pallasite.API.Packets.Quest;
using Pallasite.API.Packets.Shop;
using Pallasite.Game;
using Pallasite.Game.Alchemist;
using Pallasite.Game.Matches;
using Pallasite.Game.Persistence;
using Pallasite.Game.World;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

#pragma warning disable CA2000 // the server and the bot are disposed with the scene
namespace E2E;

/// <summary>The Alchemist (docs/design/items/alchemist.md): a piece is given, he asks, the piece goes and fragments come, or nothing</summary>
public sealed class AlchemistTests
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(15);

    private static string File => $$"""
        { "npcs": [ {{TestServer.Alchemist}} ], "fragment": {{TestServer.Fragment}}, "playerLevel": 35,
          "amounts": [ 4 ], "bands": [ { "fromLevel": 35, "percent": [ 50 ] } ] }
        """;

    private sealed record Scene(TestServer Server, HeadlessClient Bot, PlayerEntity Player, MonsterEntity Npc, List<int> Draws) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            await Bot.DisposeAsync();
            await Server.DisposeAsync();
        }
    }

    /// <summary>A level 50 player next to the Alchemist; every draw is <paramref name="roll"/> (under 50: 4 fragments) and is counted</summary>
    private static async Task<Scene> StartAsync(CancellationToken ct, int roll = 0, bool file = true, int level = 50, bool waits = false)
    {
        var server = new TestServer { Npcs = [TestServer.Alchemist], GameSettings = o => { if (waits) o.Logout = new(); } };
        await server.InitializeAsync();
        var service = server.Services.GetRequiredService<AlchemistService>();
        var draws = new List<int>();
        if (file)
        {
            Assert.True(AlchemistFile.TryParse(File, out var parsed, out var error), error);
            service.Set(parsed);
        }

        service.Roller = (_, _) =>
        {
            draws.Add(roll);
            return roll;
        };
        var (bot, _) = await server.EnterGameAsync("alchemy", "Alchemy", ct);
        var player = (PlayerEntity)server.Player("Alchemy");
        await server.OnTheTickAsync(() => player.Player.Level = (byte)level);
        var npc = server.SpawnMonster(TestServer.Alchemist, player.PositionX + 100, player.PositionY);
        await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == npc.Vid, Wait, ct);
        return new Scene(server, bot, player, npc, draws);
    }

    private static Task GiveAsync(Scene s, ItemInstance item, CancellationToken ct) =>
        s.Bot.SendAsync(new ItemGive { TargetVid = s.Npc.Vid, Window = item.Window, Position = (ushort)item.Position, Count = item.Count }, ct);

    private static Task<QuestScript> AskedAsync(Scene s, CancellationToken ct) =>
        s.Bot.WaitForAsync<QuestScript>(q => q.Source.Contains("[QUESTION", StringComparison.Ordinal), Wait, ct);

    private static async Task AnswerAsync(Scene s, byte answer, CancellationToken ct)
    {
        await s.Bot.SendAsync(new QuestAnswer { Answer = answer }, ct);
        await s.Bot.SyncAsync(ct);
    }

    private static Task<ChatOutcoming> SaysAsync(Scene s, Text text, CancellationToken ct, params object[] args) =>
        s.Bot.WaitForAsync<ChatOutcoming>(m => m.Message == text.Format(Language.Pt, args), Wait, ct);

    private static int Count(PlayerEntity p, uint item) => p.Inventory.Items.Where(i => i.ItemId == item).Sum(i => i.Count);

    private static async Task<PlayerEntity> RelogAsync(Scene s, CancellationToken ct)
    {
        var accountId = s.Player.Player.AccountId;
        await s.Bot.DisposeAsync();
        await TestServer.WaitUntilAsync(async () =>
        {
            var session = await s.Server.Services.GetRequiredService<ICacheManager>().Shared.ExistsAsync($"account:token:{accountId}");
            return s.Server.World.GetPlayer("Alchemy") is null && session == 0;
        }, "he left and was saved", ct);
        var (again, _) = await s.Server.EnterGameAsync("alchemy", "Alchemy", ct);
        await using var _ = again;
        return (PlayerEntity)s.Server.Player("Alchemy");
    }

    [Theory]
    [InlineData(0, 4)]
    [InlineData(99, 0)]
    public async Task APiece_TakenApart_IsGone_WithTheFragmentsOfTheRoll_AlsoAfterARelogAsync(int roll, int fragments)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var s = await StartAsync(ct, roll);
        var sword = await s.Server.GiveItemAsync(s.Player, TestServer.Sword50);
        await GiveAsync(s, sword, ct);
        await AskedAsync(s, ct);
        s.Draws.Should().BeEmpty("no roll before the answer");
        await AnswerAsync(s, 0, ct);
        if (fragments > 0) await SaysAsync(s, Texts.Dismantle.Got, ct, fragments);
        else await SaysAsync(s, Texts.Dismantle.Failed, ct);

        (await s.Server.ReadAsync(() => Count(s.Player, TestServer.Sword50))).Should().Be(0);
        (await s.Server.ReadAsync(() => Count(s.Player, TestServer.Fragment))).Should().Be(fragments);
        var again = await RelogAsync(s, ct);
        (await s.Server.ReadAsync(() => Count(again, TestServer.Sword50))).Should().Be(0);
        (await s.Server.ReadAsync(() => Count(again, TestServer.Fragment))).Should().Be(fragments);
    }

    [Theory]
    [InlineData((byte)1)] // "Not now", which is also what Esc sends: the last option
    [InlineData(null)] // leaves the game at the question
    public async Task NotNow_Esc_OrLeaving_ChangesNothingAsync(byte? answer)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var s = await StartAsync(ct);
        var sword = await s.Server.GiveItemAsync(s.Player, TestServer.Sword50);
        await GiveAsync(s, sword, ct);
        await AskedAsync(s, ct);
        var player = s.Player;
        if (answer is { } a) await AnswerAsync(s, a, ct);
        else player = await RelogAsync(s, ct);

        (await s.Server.ReadAsync(() => Count(player, TestServer.Sword50))).Should().Be(1);
        (await s.Server.ReadAsync(() => Count(player, TestServer.Fragment))).Should().Be(0);
        s.Draws.Should().BeEmpty();
    }

    [Theory]
    [InlineData("dropped")]
    [InlineData("worn")]
    [InlineData("in a trade")]
    [InlineData("walked away")]
    public async Task WhatChangedAtTheQuestion_IsRefusedAtTheYes_AndNothingIsLostAsync(string what)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var s = await StartAsync(ct);
        var sword = await s.Server.GiveItemAsync(s.Player, TestServer.Sword50);
        await GiveAsync(s, sword, ct);
        await AskedAsync(s, ct);
        switch (what)
        {
            case "dropped": await s.Bot.SendAsync(new ItemDrop { Window = sword.Window, Position = (ushort)sword.Position, Count = 1 }, ct); break;
            case "worn": await s.Bot.SendAsync(new ItemUse { Window = sword.Window, Position = (ushort)sword.Position }, ct); break;
            case "in a trade": await s.Server.OnTheTickAsync(() => s.Player.Bag.Mark(sword)); break; // held, as a trade window holds it
            default: await s.Server.OnTheTickAsync(() => s.Player.PositionX += 5000); break;
        }

        await s.Bot.SyncAsync(ct);
        await AnswerAsync(s, 0, ct);
        await SaysAsync(s, Texts.Digging.Busy, ct);

        s.Draws.Should().BeEmpty();
        (await s.Server.ReadAsync(() => Count(s.Player, TestServer.Fragment))).Should().Be(0);
        if (what == "worn") s.Player.Inventory.EquipmentWindow.Weapon.Should().BeSameAs(sword, "nothing was destroyed");
        else (await s.Server.ReadAsync(() => Count(s.Player, TestServer.Sword50))).Should().Be(what == "dropped" ? 0 : 1, "nothing was destroyed");
    }

    [Fact]
    public async Task ATalkLeftAtItsQuestion_EndsWhenHeAsksToLeave_AndTheSecondsRunFromThereAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var s = await StartAsync(ct, waits: true);
        var sword = await s.Server.GiveItemAsync(s.Player, TestServer.Sword50);
        await GiveAsync(s, sword, ct);
        await AskedAsync(s, ct);

        await s.Bot.ChatAsync("/logout", ct);

        await s.Bot.WaitForAsync<ChatOutcoming>(m => Enumerable.Range(8, 3).Any(n => m.Message == Texts.Commands.LeaveAfterWindow.Format(Language.Pt, n)), Wait, ct);
        (await s.Server.ReadAsync(() => s.Player.CurrentQuest)).Should().BeNull("the question is ended");
        await Task.Delay(TimeSpan.FromSeconds(10), ct);
        await s.Bot.ChatAsync("/logout", ct);
        await SaysAsync(s, Texts.Commands.LeavingIn, ct, 3);
        await s.Server.WaitOnTheTickAsync(() => s.Server.World.GetPlayer("Alchemy") is null, "he left", ct);
    }

    [Fact]
    public async Task TwoGivesAndTwoAnswers_MakeOneRollAndOnePieceAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var s = await StartAsync(ct);
        var sword = await s.Server.GiveItemAsync(s.Player, TestServer.Sword50);
        var other = await s.Server.GiveItemAsync(s.Player, TestServer.Sword55);
        await GiveAsync(s, sword, ct);
        await AskedAsync(s, ct);
        await GiveAsync(s, other, ct); // ignored: one dialog at a time
        await GiveAsync(s, sword, ct);
        await s.Bot.SyncAsync(ct);
        s.Bot.PacketLog.Count(e => !e.Sent && e.Packet is QuestScript q && q.Source.Contains("[QUESTION", StringComparison.Ordinal)).Should().Be(1);
        await s.Bot.SendAsync(new QuestAnswer { Answer = 0 }, ct);
        await AnswerAsync(s, 0, ct);
        await SaysAsync(s, Texts.Dismantle.Got, ct, 4);

        s.Draws.Should().HaveCount(1);
        (await s.Server.ReadAsync(() => Count(s.Player, TestServer.Sword50))).Should().Be(0, "the piece asked about");
        (await s.Server.ReadAsync(() => Count(s.Player, TestServer.Sword55))).Should().Be(1);
        (await s.Server.ReadAsync(() => Count(s.Player, TestServer.Fragment))).Should().Be(4);
    }

    [Theory]
    [InlineData("bound")]
    [InlineData("low piece")]
    [InlineData("arrows")]
    [InlineData("low player")]
    [InlineData("full bag")]
    public async Task WhatHeDoesNotTake_GetsItsLine_AndNothingChangesAsync(string what)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var s = await StartAsync(ct, level: what == "low player" ? 34 : 50);
        var id = what switch { "low piece" => TestServer.Sword34, "arrows" => TestServer.Arrows, _ => TestServer.Sword50 };
        var piece = await s.Server.GiveItemAsync(s.Player, id, i =>
        {
            i.Bound = what == "bound";
            if (what == "arrows") i.Count = 50;
        });
        if (what == "full bag")
        {
            for (var i = 0; i < 200; i++)
            {
                try
                {
                    await s.Server.GiveItemAsync(s.Player, TestServer.Sword34);
                }
                catch (InvalidOperationException)
                {
                    break;
                }
            }
        }

        await GiveAsync(s, piece, ct);
        var (line, args) = what switch
        {
            "bound" => (Texts.Dismantle.Bound, Array.Empty<object>()),
            "low player" => (Texts.Dismantle.TooLow, [35]),
            "full bag" => (Texts.Dismantle.NoRoom, []),
            _ => (Texts.Dismantle.NotThis, [35]),
        };
        await SaysAsync(s, line, ct, args);

        (await s.Server.ReadAsync(() => Count(s.Player, id))).Should().BeGreaterThanOrEqualTo(piece.Count);
        (await s.Server.ReadAsync(() => Count(s.Player, TestServer.Fragment))).Should().Be(0);
        s.Draws.Should().BeEmpty();
        s.Player.CurrentQuest.Should().BeNull("he asked nothing");
    }

    [Fact]
    public async Task WithNoFile_ThePieceStays_AndNothingIsSaidAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var s = await StartAsync(ct, file: false);
        var sword = await s.Server.GiveItemAsync(s.Player, TestServer.Sword50);
        await s.Bot.SyncAsync(ct);
        await GiveAsync(s, sword, ct);
        await s.Bot.SyncAsync(ct);

        s.Bot.PacketLog.Should().NotContain(e => !e.Sent && e.Packet is QuestScript);
        s.Player.CurrentQuest.Should().BeNull();
        (await s.Server.ReadAsync(() => Count(s.Player, TestServer.Sword50))).Should().Be(1);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AClickOnHim_StillOpensHisShopAsync(bool file)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var s = await StartAsync(ct, file: file);
        var shop = new Shop(s.Server.Services.GetRequiredService<IItemManager>(), NullLogger.Instance);
        shop.AddItem(TestServer.Sword, 1, 10);
        s.Server.Services.GetRequiredService<GameEventManager>().RegisterNpcClickEvent("E2E shop", TestServer.Alchemist, (p, vid) =>
        {
            shop.Open(p, vid);
            return Task.CompletedTask;
        });
        await s.Bot.SendAsync(new ClickNpc { Vid = s.Npc.Vid }, ct);
        await s.Bot.WaitForAsync<ShopOpen>(o => o.Vid == s.Npc.Vid, Wait, ct);
    }

    [Theory]
    [InlineData("upgraded")]
    [InlineData("a stone")]
    [InlineData("a bonus")]
    public async Task APieceThatIsNotWhatWasAskedAbout_IsRefusedAsync(string what)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var s = await StartAsync(ct);
        var sword = await s.Server.GiveItemAsync(s.Player, TestServer.Sword50);
        await GiveAsync(s, sword, ct);
        await AskedAsync(s, ct);
        await s.Server.OnTheTickAsync(() =>
        {
            if (what == "upgraded") sword.ItemId = TestServer.Sword55;
            else if (what == "a stone") sword.Sockets[0] = (int)TestServer.PenetrationStone;
            else sword.Attributes[0] = new ItemAttribute(1, 5);
        });
        await AnswerAsync(s, 0, ct);
        await SaysAsync(s, Texts.Digging.Busy, ct);

        s.Draws.Should().BeEmpty();
        await s.Server.OnTheTickAsync(() => s.Player.Inventory.Items.Should().Contain(sword));
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, false)] // an open socket
    [InlineData((int)TestServer.PenetrationStone, true)]
    public async Task TheQuestion_SaysThatTheStonesAreLost_OnlyWhenThePieceHoldsSomeAsync(int socket, bool says)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var s = await StartAsync(ct);
        var sword = await s.Server.GiveItemAsync(s.Player, TestServer.Sword50, i => i.Sockets[0] = socket);
        await GiveAsync(s, sword, ct);

        (await AskedAsync(s, ct)).Source.Contains(Texts.Dismantle.Stones.Format(Language.Pt), StringComparison.Ordinal).Should().Be(says);
    }

    [Fact]
    public async Task DeadAtTheAnswer_IsRefusedAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var s = await StartAsync(ct);
        var sword = await s.Server.GiveItemAsync(s.Player, TestServer.Sword50);
        var service = s.Server.Services.GetRequiredService<AlchemistService>();
        Task? answering = null;
        await s.Server.OnTheTickAsync(() =>
        {
            s.Player.Die(); // the death closes the question too; this is the answer that would still get through
            answering = service.DismantleAsync(s.Player, TestServer.Alchemist, s.Player.Map!, AskedPiece.Of(sword));
        });
        await answering!;
        await SaysAsync(s, Texts.Refusal.Dead, ct);

        s.Draws.Should().BeEmpty();
        (await s.Server.ReadAsync(() => Count(s.Player, TestServer.Sword50))).Should().Be(1);
    }

    [Fact]
    public async Task InAMatchAtTheAnswer_IsRefusedAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var s = await StartAsync(ct);
        var (other, _) = await s.Server.EnterGameAsync("rival", "Rival", ct);
        await using var _other = other;
        var sword = await s.Server.GiveItemAsync(s.Player, TestServer.Sword50);
        var service = s.Server.Services.GetRequiredService<AlchemistService>();
        var arena = s.Server.Services.GetRequiredService<ArenaService>();
        var site = new ArenaSite(TestServer.MapName, [(800, 800)], [(810, 800)]);
        var started = default(MatchStartResult);
        await s.Server.OnTheTickAsync(() => started = arena.TryStart([s.Player.Player.Id], [s.Server.Player("Rival").Player.Id], 20, site));
        started.Started.Should().BeTrue($"{started.Why}");
        await Task.WhenAll(s.Server.FollowWarpAsync("alchemy", s.Bot, "Alchemy", ct), s.Server.FollowWarpAsync("rival", other, "Rival", ct));
        var player = (PlayerEntity)s.Server.Player("Alchemy"); // in the match now
        var taken = true;
        await s.Server.OnTheTickAsync(() => taken = service.MayTake(player, player.Inventory.Items.Single(i => i.Id == sword.Id)));

        taken.Should().BeFalse();
        await SaysAsync(s, Texts.Refusal.Match, ct);
    }

    [Theory]
    [InlineData("before the write")]
    [InlineData("during the write")]
    public async Task ForAPlayerWhoLeft_ThereIsNoTextAsync(string when)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var s = await StartAsync(ct);
        var sword = await s.Server.GiveItemAsync(s.Player, TestServer.Sword50);
        var service = s.Server.Services.GetRequiredService<AlchemistService>();
        Task? exchange = null;
        await s.Server.OnTheTickAsync(() =>
        {
            if (when == "before the write") s.Player.LeftTheGame = true;
            exchange = service.ExchangeAsync(s.Player, sword);
            s.Player.LeftTheGame = true;
        });
        await exchange!;
        await s.Server.OnTheTickAsync(() => s.Player.LeftTheGame = false); // so that the bot can still be heard
        await s.Bot.SyncAsync(ct);

        string[] texts = [Texts.Digging.Busy.Format(Language.Pt), Texts.Dismantle.Got.Format(Language.Pt, 4)];
        s.Bot.PacketLog.Should().NotContain(e => !e.Sent && e.Packet is ChatOutcoming && texts.Contains(((ChatOutcoming)e.Packet).Message));
    }
}
