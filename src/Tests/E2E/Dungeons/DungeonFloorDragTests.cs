using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Pallasite.API.Game.Types;
using Pallasite.API.Packets;
using Pallasite.API.Packets.Party;
using Pallasite.API.Packets.PrivateShop;
using Pallasite.API.Core.Models;
using Pallasite.API;
using Pallasite.API.Game.Types.Combat;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.World;
using Pallasite.API.Packets.Exchange;
using Pallasite.API.Packets.QuickBar;
using Pallasite.API.Game.Types.Items;
using Pallasite.Game;
using Pallasite.Game.Dungeons;
using Pallasite.Game.Extensions;
using Pallasite.Game.Persistence;
using Pallasite.Game.World;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>Who drags the item to the object of an open floor, and when (docs/design/dungeons/catacomb-pieces.md, M8)</summary>
public sealed class DungeonFloorDragTests
{
    private const uint Obelisk = 21_110;
    private const string Floor = "metin2_map_base";
    private static readonly TimeSpan Timeout = HeadlessClient.DefaultTimeout;

    private sealed record OnFloor(TestServer Server, HeadlessClient A, HeadlessClient B, uint Object) : IAsyncDisposable
    {
        public PlayerEntity P(int n) => (PlayerEntity)Server.Player("Arrasta" + n);

        public async ValueTask DisposeAsync()
        {
            await A.DisposeAsync();
            await B.DisposeAsync();
            await Server.DisposeAsync();
        }
    }

    /// <summary>Two of a party with the quest, on the floor beside the object</summary>
    private static async Task<OnFloor> PairAsync(CancellationToken ct)
    {
#pragma warning disable CA2000 // what is returned disposes it
        var server = new TestServer
#pragma warning restore CA2000
        {
            Dungeons = new Dictionary<string, string> { ["boss_cave.json"] = DungeonFloorTests.Cave.Replace("\"minPlayers\": 2", "\"minPlayers\": 1", StringComparison.Ordinal) },
            QuestTexts = new Dictionary<string, string> { ["shipped/proof.quest"] = Newcomer.Stub("proof", Obelisk) },
            Npcs = [Obelisk],
            MoreMaps = [$"{Floor} 0 0 4 4"],
            GameSettings = o => (o.Dungeons.EntryEverySeconds, o.Dungeons.ConsentSeconds, o.Portals.FightSeconds, o.Portals.WarpSeconds,
                o.PrivateShops.RequiredItem, o.PrivateShops.SafeZoneOnly) = (0, 0, 0, 0, 0u, false),
        };
        await server.InitializeAsync();
        var guard = server.SpawnGuard(101, TestServer.StartX + 300, TestServer.StartY);
        var (a, _) = await server.EnterGameAsync("arrasta1", "Arrasta1", ct);
        var (b, _) = await server.EnterGameAsync("arrasta2", "Arrasta2", ct);
        PlayerEntity P(int n) => (PlayerEntity)server.Player("Arrasta" + n);
        await a.SendAsync(new PartyInviteRequest { Vid = P(2).Vid }, ct);
        await b.WaitForAsync<PartyInvite>(p => p.LeaderVid == P(1).Vid, Timeout, ct);
        await b.SendAsync(new PartyInviteAnswer { LeaderVid = P(1).Vid, Accept = 1 }, ct);
        await a.WaitForAsync<PartyLink>(p => p.Pid == P(2).Player.Id, Timeout, ct);
        foreach (var (n, bot) in new[] { (1, a), (2, b) })
        {
            await server.OnTheTickAsync(() => P(n).QuestOf("proof").State.SetName("done"));
            await TestServer.WaitUntilAsync(async () => await server.ReadAsync(() => P(n).Map?.GetEntity(guard.Vid) is not null), "the guard", ct);
            await bot.SendAsync(new ClickNpc { Vid = guard.Vid }, ct);
            await server.FollowWarpAsync("arrasta" + n, bot, "Arrasta" + n, ct);
        }

        MonsterEntity? Object() => P(1).Map!.Entities.OfType<MonsterEntity>().FirstOrDefault(m => m.Proto.Id == Obelisk);
        await TestServer.WaitUntilAsync(async () => await server.ReadAsync(() => Object() is not null), "the object of the floor", ct);
        var (vid, x, y) = await server.ReadAsync(() => (Object()!.Vid, Object()!.PositionX, Object()!.PositionY));
        await server.OnTheTickAsync(() =>
        {
            P(1).PlaceAt(x + 100, y);
            P(2).PlaceAt(x - 100, y);
        });
        return new OnFloor(server, a, b, vid);
    }

    [Fact]
    public async Task TwoDragsInOneTick_MakeOneCopyAndTakeOneItemAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var floor = await PairAsync(ct);
        var server = floor.Server;
        var first = await server.GiveItemAsync(floor.P(1), TestServer.UselessItem);
        var second = await server.GiveItemAsync(floor.P(2), TestServer.UselessItem);

        await server.OnTheTickAsync(() =>
        {
            var dungeons = server.Services.GetRequiredService<DungeonManager>();
            var npc = floor.P(1).Map!.GetEntity(floor.Object)!;
            dungeons.Takes(npc, floor.P(1), first);
            dungeons.Takes(npc, floor.P(2), second);
        });

        await floor.B.WaitForAsync<ChatOutcoming>(m => m.Message == Texts.Dungeons.GroupInside.Format(Language.Pt), Timeout, ct);
        await Task.WhenAll(server.FollowWarpAsync("arrasta1", floor.A, "Arrasta1", ct), server.FollowWarpAsync("arrasta2", floor.B, "Arrasta2", ct));
        (await server.ReadAsync(() => (floor.P(1).SpendableOf(TestServer.UselessItem), floor.P(2).SpendableOf(TestServer.UselessItem),
            floor.P(1).SpawnedOn == floor.P(2).SpawnedOn))).Should().Be((0, 1, true));
    }

    [Fact]
    public async Task ADragWithTheServerFull_TakesNobodyAndKeepsTheItemAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var floor = await PairAsync(ct);
        var server = floor.Server;
        var key = await server.GiveItemAsync(floor.P(1), TestServer.UselessItem);
        await server.OnTheTickAsync(() => server.Services.GetRequiredService<IOptions<GameOptions>>().Value.Dungeons.MaxMonstersOfCopies = DungeonFile.MaxMonstersAtOnce - 1);

        await floor.A.SendAsync(new ItemGive { TargetVid = floor.Object, Window = key.Window, Position = (ushort)key.Position, Count = 1 }, ct);

        await floor.A.WaitForAsync<ChatOutcoming>(m => m.Message == Texts.Dungeons.ServerBusy.Format(Language.Pt), Timeout, ct);
        (await server.ReadAsync(() => (floor.P(1).SpendableOf(TestServer.UselessItem), floor.P(1).CopyPlace, floor.P(2).CopyPlace))).Should().Be((1, null, null));
    }

    [Fact]
    public async Task ADraggerInATrade_TakesNobodyAndKeepsHisItemAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var floor = await PairAsync(ct);
        var server = floor.Server;
        var key = await server.GiveItemAsync(floor.P(1), TestServer.UselessItem);
        await floor.A.SendAsync(new ExchangeRequest { Action = ExchangeAction.Start, Arg1 = floor.P(2).Vid }, ct);
        await TestServer.WaitUntilAsync(async () => await server.ReadAsync(() => floor.P(1).Trade is not null), "the trade", ct);

        await floor.A.SendAsync(new ItemGive { TargetVid = floor.Object, Window = key.Window, Position = (ushort)key.Position, Count = 1 }, ct);

        await floor.A.WaitForAsync<ChatOutcoming>(m => m.Message == Texts.Dungeons.Busy.Format(Language.Pt, "Arrasta1"), Timeout, ct);
        (await server.ReadAsync(() => (floor.P(1).SpendableOf(TestServer.UselessItem), floor.P(1).CopyPlace, floor.P(2).CopyPlace))).Should().Be((1, null, null));
    }

    [Fact]
    public async Task ADraggerWithHisShopOpen_TakesNobodyAndKeepsHisItemAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var floor = await PairAsync(ct);
        var server = floor.Server;
        var key = await server.GiveItemAsync(floor.P(1), TestServer.UselessItem);
        await server.GiveItemAsync(floor.P(1), TestServer.Sword);
        var sword = await floor.A.WaitForAsync<SetItem>(i => i.ItemId == TestServer.Sword, Timeout, ct);
        await floor.A.SendAsync(new MyShopBuild
        {
            Sign = "Loja",
            Items = [new MyShopItem { ItemId = sword.ItemId, Count = 1, Window = sword.Window, Position = sword.Position, Price = 300, DisplayPosition = 0 }],
        }, ct);
        await TestServer.WaitUntilAsync(async () => await server.ReadAsync(() => floor.P(1).OwnShop is not null), "the shop", ct);

        await floor.A.SendAsync(new ItemGive { TargetVid = floor.Object, Window = key.Window, Position = (ushort)key.Position, Count = 1 }, ct);
        // the line after it is answered in order: the drag was read by then
        await floor.A.SendAsync(new ChatIncoming { MessageType = ChatMessageType.NORMAL, Message = "depois" }, ct);
        await floor.A.WaitForAsync<ChatOutcoming>(m => m.Message.Contains("depois", StringComparison.Ordinal), Timeout, ct);

        (await server.ReadAsync(() => (floor.P(1).SpendableOf(TestServer.UselessItem), floor.P(1).CopyPlace, floor.P(2).CopyPlace))).Should().Be((1, null, null));
    }

    [Fact]
    public async Task WhoLeftTheParty_IsNotTakenUpAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var floor = await PairAsync(ct);
        var server = floor.Server;
        var key = await server.GiveItemAsync(floor.P(1), TestServer.UselessItem);
        await floor.B.SendAsync(new PartyLeave { Pid = 0 }, ct);
        await TestServer.WaitUntilAsync(async () => await server.ReadAsync(() => floor.P(2).Party is null), "out of the party", ct);

        await floor.A.SendAsync(new ItemGive { TargetVid = floor.Object, Window = key.Window, Position = (ushort)key.Position, Count = 1 }, ct);
        await server.FollowWarpAsync("arrasta1", floor.A, "Arrasta1", ct);

        (await server.ReadAsync(() => (((Map)floor.P(1).SpawnedOn!).IsCopy, ((Map)floor.P(2).SpawnedOn!).IsCopy, floor.P(2).CopyPlace))).Should().Be((true, false, null));
    }

    [Fact]
    public async Task WhoLogsInOnTheFloorOfADungeonThatIsOff_IsPutAtTheExitAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer
        {
            Dungeons = new Dictionary<string, string> { ["boss_cave.json"] = DungeonFloorTests.Cave.Replace("\"id\": \"boss_cave\",", "\"id\": \"boss_cave\", \"enabled\": false,", StringComparison.Ordinal) },
            QuestTexts = new Dictionary<string, string> { ["shipped/proof.quest"] = Newcomer.Stub("proof", Obelisk) },
            Npcs = [Obelisk],
            MoreMaps = [$"{Floor} 0 0 4 4"],
        };
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("arrasta3", "Arrasta3", ct);
        var floor = await server.ReadAsync(() => ((World)server.Services.GetRequiredService<Pallasite.API.Game.World.IWorld>()).GetMapByName(Floor)!.Position);
        await server.OnTheTickAsync(() => ((PlayerEntity)server.Player("Arrasta3")).QuestOf("proof").State.SetName("done"));
        await bot.DisposeAsync();
        await server.WaitForTheSessionToEndAsync("arrasta3", ct);
        using (var scope = server.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<GameDbContext>().Players.Where(x => x.Name == "Arrasta3")
                .ExecuteUpdateAsync(x => x.SetProperty(p => p.PositionX, (int)floor.X + 1_000).SetProperty(p => p.PositionY, (int)floor.Y + 1_000), ct);
        }

        var (again, _) = await server.EnterGameAsync("arrasta3", "Arrasta3", ct);
        await using var _again = again;

        (await server.ReadAsync(() => server.Player("Arrasta3").Map!.Name)).Should().Be(TestServer.MapName);
    }
}
