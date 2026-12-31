using AwesomeAssertions;
using Pallasite.API;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Game.World;
using Pallasite.API.Packets;
using Pallasite.API.Packets.Party;
using Pallasite.Game;
using Pallasite.Game.World;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>An open first floor, left through an object (docs/design/dungeons/catacomb-pieces.md, M8)</summary>
public sealed class DungeonFloorTests
{
    private static readonly TimeSpan Timeout = HeadlessClient.DefaultTimeout;

    private const uint Obelisk = 21_110;
    private const string Floor = "metin2_map_base";

    internal static string Cave => $$"""
        {
          "id": "boss_cave", "map": "{{Floor}}",
          "entry": { "npc": 101, "map": "metin2_map_a1", "minLevel": 1, "maxLevel": 100, "minPlayers": 2, "maxPlayers": 8, "x": 800, "y": 800, "needsQuest": "proof", "waitMinutes": 30 },
          "exit": { "map": "metin2_map_a1", "x": 654, "y": 701 },
          "timeLimitSeconds": 600,
          "sharedFloor": { "at": { "x": 700, "y": 700 }, "npc": {{Obelisk}}, "x": 710, "y": 700, "item": {{TestServer.UselessItem}} },
          "phases": [ { "at": { "x": 800, "y": 800 }, "spawn": [ { "monster": 101, "x": 820, "y": 820 } ], "until": { "killed": "all" } } ]
        }
        """;

    [Fact]
    public async Task TheGuardTakesToTheFloor_AndTheItemDraggedThereTakesThePartyUpAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer
        {
            Dungeons = new Dictionary<string, string> { ["boss_cave.json"] = Cave },
            QuestTexts = new Dictionary<string, string> { ["shipped/proof.quest"] = Newcomer.Stub("proof", Obelisk) },
            Npcs = [Obelisk],
            MoreMaps = [$"{Floor} 0 0 4 4"],
            GameSettings = o => (o.Dungeons.EntryEverySeconds, o.Dungeons.ConsentSeconds, o.Portals.FightSeconds, o.Portals.WarpSeconds) = (0, 0, 0, 0),
        };
        await server.InitializeAsync();
        var guard = server.SpawnGuard(101, TestServer.StartX + 300, TestServer.StartY);
        var (a, _) = await server.EnterGameAsync("piso1", "Piso1", ct);
        var (b, _) = await server.EnterGameAsync("piso2", "Piso2", ct);
        var (c, _) = await server.EnterGameAsync("piso3", "Piso3", ct);
        await using var _a = a;
        await using var _b = b;
        await using var _c = c;
        PlayerEntity P(int n) => (PlayerEntity)server.Player("Piso" + n);
        await a.SendAsync(new PartyInviteRequest { Vid = P(2).Vid }, ct);
        await b.WaitForAsync<PartyInvite>(p => p.LeaderVid == P(1).Vid, Timeout, ct);
        await b.SendAsync(new PartyInviteAnswer { LeaderVid = P(1).Vid, Accept = 1 }, ct);
        await a.WaitForAsync<PartyLink>(p => p.Pid == P(2).Player.Id, Timeout, ct);
        await server.OnTheTickAsync(() =>
        {
            P(1).QuestOf("proof").State.SetName("done");
            P(3).QuestOf("proof").State.SetName("done");
        });
        foreach (var n in new[] { 1, 2, 3 })
        {
            await TestServer.WaitUntilAsync(async () => await server.ReadAsync(() => P(n).Map?.GetEntity(guard.Vid) is not null), "the guard", ct);
        }

        await b.SendAsync(new ClickNpc { Vid = guard.Vid }, ct);
        await b.SyncAsync(ct);
        (await server.ReadAsync(() => ((Map)P(2).Map!).Name)).Should().Be("metin2_map_a1", "he has not finished the quest");
        await server.OnTheTickAsync(() => P(2).QuestOf("proof").State.SetName("done"));

        foreach (var (n, bot) in new[] { (1, a), (2, b), (3, c) })
        {
            await bot.SendAsync(new ClickNpc { Vid = guard.Vid }, ct);
            await server.FollowWarpAsync("piso" + n, bot, "Piso" + n, ct);
        }

        (await server.ReadAsync(() => (((Map)P(1).Map!).Name, ((Map)P(1).Map!).IsCopy, P(1).CopyPlace))).Should().Be((Floor, false, null));
        MonsterEntity? Object() => P(1).Map!.Entities.OfType<MonsterEntity>().FirstOrDefault(m => m.Proto.Id == Obelisk);
        await TestServer.WaitUntilAsync(async () => await server.ReadAsync(() => Object() is not null), "the object of the floor", ct);
        var (vid, x, y) = await server.ReadAsync(() => (Object()!.Vid, Object()!.PositionX, Object()!.PositionY));
        await server.OnTheTickAsync(() =>
        {
            P(1).PlaceAt(x + 100, y);
            P(2).PlaceAt(x + 6000, y + 6000); // anywhere on the floor
            P(3).PlaceAt(x - 100, y);
        });

        // a stranger alone: too few, and the thing stays
        var alone = await server.GiveItemAsync(P(3), TestServer.UselessItem);
        await c.SendAsync(new ItemGive { TargetVid = vid, Window = alone.Window, Position = (ushort)alone.Position, Count = 1 }, ct);
        await c.WaitForAsync<ChatOutcoming>(m => m.Message == Pallasite.Game.Texts.Dungeons.Members.Format(Language.Pt, 2, 8), Timeout, ct);

        var key = await server.GiveItemAsync(P(1), TestServer.UselessItem);
        await a.SendAsync(new ItemGive { TargetVid = vid, Window = key.Window, Position = (ushort)key.Position, Count = 1 }, ct);
        await Task.WhenAll(server.FollowWarpAsync("piso1", a, "Piso1", ct), server.FollowWarpAsync("piso2", b, "Piso2", ct));
        (await server.ReadAsync(() => (((Map)P(1).SpawnedOn!).IsCopy, P(2).SpawnedOn == P(1).SpawnedOn))).Should().Be((true, true));
        (await server.ReadAsync(() => (P(1).SpendableOf(TestServer.UselessItem), P(3).SpendableOf(TestServer.UselessItem), ((Map)P(3).SpawnedOn!).IsCopy))).Should().Be((0, 1, false));

        // one comes back down while the run is open and drags another: told why, and it stays
        await server.OnTheTickAsync(() => P(2).LeaveByWill(0));
        await server.FollowWarpAsync("piso2", b, "Piso2", ct);
        await server.OnTheTickAsync(() => P(2).EnterFloor(x + 100, y)); // as his guard would: here his wait has begun
        await server.FollowWarpAsync("piso2", b, "Piso2", ct);
        var second = await server.GiveItemAsync(P(2), TestServer.UselessItem);
        await TestServer.WaitUntilAsync(async () => await server.ReadAsync(() => P(2).Map?.GetEntity(vid) is not null), "the object", ct);
        await b.SendAsync(new ItemGive { TargetVid = vid, Window = second.Window, Position = (ushort)second.Position, Count = 1 }, ct);
        await b.WaitForAsync<ChatOutcoming>(m => m.Message == Pallasite.Game.Texts.Dungeons.GroupInside.Format(Language.Pt), Timeout, ct);
        (await server.ReadAsync(() => P(2).SpendableOf(TestServer.UselessItem))).Should().Be(1);
    }

    /// <summary>A worn piece is not the thing asked: it stays on, and no other stack of the bag is taken in its place</summary>
    [Fact]
    public async Task AWornPieceDraggedToTheObject_IsRefused_AndNoOtherIsTakenAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer
        {
            Dungeons = new Dictionary<string, string>
            {
                ["boss_cave.json"] = Cave.Replace("\"minPlayers\": 2", "\"minPlayers\": 1", StringComparison.Ordinal)
                    .Replace($"\"item\": {TestServer.UselessItem}", $"\"item\": {TestServer.Armour}", StringComparison.Ordinal),
            },
            QuestTexts = new Dictionary<string, string> { ["shipped/proof.quest"] = Newcomer.Stub("proof", Obelisk) },
            Npcs = [Obelisk],
            MoreMaps = [$"{Floor} 0 0 4 4"],
            GameSettings = o => (o.Dungeons.EntryEverySeconds, o.Dungeons.ConsentSeconds, o.Portals.FightSeconds, o.Portals.WarpSeconds) = (0, 0, 0, 0),
        };
        await server.InitializeAsync();
        var guard = server.SpawnGuard(101, TestServer.StartX + 300, TestServer.StartY);
        var (a, _) = await server.EnterGameAsync("veste1", "Veste1", ct);
        await using var _a = a;
        PlayerEntity P() => (PlayerEntity)server.Player("Veste1");
        await server.OnTheTickAsync(() => P().QuestOf("proof").State.SetName("done"));
        await TestServer.WaitUntilAsync(async () => await server.ReadAsync(() => P().Map?.GetEntity(guard.Vid) is not null), "the guard", ct);
        await a.SendAsync(new ClickNpc { Vid = guard.Vid }, ct);
        await server.FollowWarpAsync("veste1", a, "Veste1", ct);

        MonsterEntity? Object() => P().Map!.Entities.OfType<MonsterEntity>().FirstOrDefault(m => m.Proto.Id == Obelisk);
        await TestServer.WaitUntilAsync(async () => await server.ReadAsync(() => Object() is not null), "the object of the floor", ct);
        var (vid, x, y) = await server.ReadAsync(() => (Object()!.Vid, Object()!.PositionX, Object()!.PositionY));
        await server.OnTheTickAsync(() => P().PlaceAt(x + 100, y));
        await server.GiveItemAsync(P(), TestServer.Armour);
        var bag = await a.WaitForAsync<SetItem>(i => i.ItemId == TestServer.Armour, Timeout, ct);
        await a.SendAsync(new ItemUse { Window = bag.Window, Position = bag.Position }, ct);
        await TestServer.WaitUntilAsync(async () => await server.ReadAsync(() => P().Inventory.EquipmentWindow.Body is not null), "the armour on", ct);
        await server.GiveItemAsync(P(), TestServer.Armour); // a second one, free in the bag
        var worn = await server.ReadAsync(() => (ushort)P().Inventory.EquipmentWindow.Body!.Position);

        await a.SendAsync(new ItemGive { TargetVid = vid, Window = WindowType.INVENTORY, Position = worn, Count = 1 }, ct);
        await a.WaitForAsync<ChatOutcoming>(m => m.Message == Pallasite.Game.Texts.Dungeons.ItemNotFree.Format(Language.Pt), Timeout, ct);

        (await server.ReadAsync(() => (P().SpendableOf(TestServer.Armour), P().Inventory.EquipmentWindow.Body is not null, P().CopyPlace))).Should().Be((1, true, null));
    }

    /// <summary>Only the guard and a login put somebody on an open floor; who no longer meets its entry logs in at the exit</summary>
    [Fact]
    public async Task TheOpenFloor_RefusesOtherRoads_AndALoginThereAsksTheLevelAndTheQuestAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer
        {
            Dungeons = new Dictionary<string, string> { ["boss_cave.json"] = Cave },
            QuestTexts = new Dictionary<string, string> { ["shipped/proof.quest"] = Newcomer.Stub("proof", Obelisk) },
            Npcs = [Obelisk],
            MoreMaps = [$"{Floor} 0 0 4 4"],
            GameSettings = o => (o.Dungeons.EntryEverySeconds, o.Dungeons.ConsentSeconds, o.Portals.FightSeconds, o.Portals.WarpSeconds) = (0, 0, 0, 0),
        };
        await server.InitializeAsync();
        var guard = server.SpawnGuard(101, TestServer.StartX + 300, TestServer.StartY);
        var (a, _) = await server.EnterGameAsync("volta1", "Volta1", ct);
        PlayerEntity P() => (PlayerEntity)server.Player("Volta1");
        await server.OnTheTickAsync(() => P().QuestOf("proof").State.SetName("done"));
        await TestServer.WaitUntilAsync(async () => await server.ReadAsync(() => P().Map?.GetEntity(guard.Vid) is not null), "the guard", ct);

        var floor = await server.ReadAsync(() => ((World)server.Services.GetRequiredService<IWorld>()).GetMapByName(Floor)!.Position);
        var (x, y) = ((int)floor.X + 1_000, (int)floor.Y + 1_000);
        (await server.ReadAsync(() => (P().TryTravel(x, y), P().WarpTo))).Should().Be((false, null), "no portal nor teleport goes there");
        await server.OnTheTickAsync(() => P().Teleport(x, y));
        (await server.ReadAsync(() => P().WarpTo)).Should().BeNull("nor any other move of the server");

        await a.SendAsync(new ClickNpc { Vid = guard.Vid }, ct);
        await server.FollowWarpAsync("volta1", a, "Volta1", ct);
        await server.OnTheTickAsync(() => P().QuestOf("proof").State.SetName("done"));

        async Task<string> RelogAsync()
        {
            await a.DisposeAsync();
            await server.WaitForTheSessionToEndAsync("volta1", ct);
            (a, _) = await server.EnterGameAsync("volta1", "Volta1", ct);
            return await server.ReadAsync(() => P().Map!.Name);
        }

        await using var closing = new Closing(() => a.DisposeAsync());
        (await RelogAsync()).Should().Be(Floor, "where he logged out");
        await server.OnTheTickAsync(() => P().Player.Level = 101); // past maxLevel
        (await RelogAsync()).Should().Be(TestServer.MapName, "the exit");
    }

    private sealed class Closing(Func<ValueTask> close) : IAsyncDisposable
    {
        public ValueTask DisposeAsync() => close();
    }

    /// <summary>Who drags is not left below: what he lacks refuses the drag, nothing is taken and nobody goes up</summary>
    [Fact]
    public async Task ADraggerWhoCannotGo_TakesNobodyAndPaysNothingAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer
        {
            Dungeons = new Dictionary<string, string> { ["boss_cave.json"] = Cave.Replace("\"minPlayers\": 2", "\"minPlayers\": 1", StringComparison.Ordinal) },
            QuestTexts = new Dictionary<string, string> { ["shipped/proof.quest"] = Newcomer.Stub("proof", Obelisk) },
            Npcs = [Obelisk],
            MoreMaps = [$"{Floor} 0 0 4 4"],
            GameSettings = o => (o.Dungeons.EntryEverySeconds, o.Dungeons.ConsentSeconds, o.Portals.FightSeconds, o.Portals.WarpSeconds) = (0, 0, 0, 0),
        };
        await server.InitializeAsync();
        var guard = server.SpawnGuard(101, TestServer.StartX + 300, TestServer.StartY);
        var (a, _) = await server.EnterGameAsync("fica1", "Fica1", ct);
        var (b, _) = await server.EnterGameAsync("fica2", "Fica2", ct);
        await using var _a = a;
        await using var _b = b;
        PlayerEntity P(int n) => (PlayerEntity)server.Player("Fica" + n);
        await a.SendAsync(new PartyInviteRequest { Vid = P(2).Vid }, ct);
        await b.WaitForAsync<PartyInvite>(p => p.LeaderVid == P(1).Vid, Timeout, ct);
        await b.SendAsync(new PartyInviteAnswer { LeaderVid = P(1).Vid, Accept = 1 }, ct);
        await a.WaitForAsync<PartyLink>(p => p.Pid == P(2).Player.Id, Timeout, ct);
        await server.OnTheTickAsync(() =>
        {
            P(1).QuestOf("proof").State.SetName("done");
            P(2).QuestOf("proof").State.SetName("done");
        });
        foreach (var (n, bot) in new[] { (1, a), (2, b) })
        {
            await TestServer.WaitUntilAsync(async () => await server.ReadAsync(() => P(n).Map?.GetEntity(guard.Vid) is not null), "the guard", ct);
            await bot.SendAsync(new ClickNpc { Vid = guard.Vid }, ct);
            await server.FollowWarpAsync("fica" + n, bot, "Fica" + n, ct);
        }

        MonsterEntity? Object() => P(1).Map!.Entities.OfType<MonsterEntity>().FirstOrDefault(m => m.Proto.Id == Obelisk);
        await TestServer.WaitUntilAsync(async () => await server.ReadAsync(() => Object() is not null), "the object of the floor", ct);
        var (vid, x, y) = await server.ReadAsync(() => (Object()!.Vid, Object()!.PositionX, Object()!.PositionY));
        await server.OnTheTickAsync(() =>
        {
            P(1).PlaceAt(x + 100, y);
            P(1).Player.Level = 101; // past maxLevel
        });
        var key = await server.GiveItemAsync(P(1), TestServer.UselessItem);

        await a.SendAsync(new ItemGive { TargetVid = vid, Window = key.Window, Position = (ushort)key.Position, Count = 1 }, ct);
        await a.WaitForAsync<ChatOutcoming>(m => m.Message == Pallasite.Game.Texts.Dungeons.Level.Format(Language.Pt, "Fica1", 1, 100), Timeout, ct);

        (await server.ReadAsync(() => (P(1).SpendableOf(TestServer.UselessItem), P(1).CopyPlace, P(2).CopyPlace))).Should().Be((1, null, null));
    }
}

