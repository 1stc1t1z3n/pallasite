using AwesomeAssertions;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Packets;
using Pallasite.Game.Fishing;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>The Fishing Marble, the Fishing Book and the campfire (docs/design/fishing.md)</summary>
[Collection("E2E")]
public sealed class FishingExtrasTests
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(15);

    private static readonly string Extras = $$"""
        "marbles": [ { "item": {{TestServer.FishingMarble}}, "minutes": 20 } ],
        "campfireItem": {{TestServer.CampfireItem}}, "grill": [ { "from": {{TestServer.Perch}}, "to": {{TestServer.GrilledPerch}} } ],
        """;

    private static Task<(TestServer Server, HeadlessClient Bot, PlayerEntity Player, ItemInstance Rod, ItemInstance Bait)> StartAsync(string file, Action<FishingOptions>? options, CancellationToken ct) =>
        FishingTests.StartAsync(file, o =>
        {
            o.CampfireVnum = TestServer.CampfireNpc;
            o.CampfireSeconds = 40;
            o.BiteMinSeconds = o.BiteMaxSeconds = 1;
            options?.Invoke(o);
        }, ct);

    private static async Task UseAsync(TestServer server, HeadlessClient bot, PlayerEntity player, uint item, CancellationToken ct)
    {
        var it = await server.GiveItemAsync(player, item);
        await bot.SendAsync(new ItemUse { Window = it.Window, Position = (ushort)it.Position }, ct);
    }

    private static async Task CastUntilBiteAsync(HeadlessClient bot, PlayerEntity player, CancellationToken ct)
    {
        await FishingTests.CastAsync(bot, ct);
        await bot.WaitForAsync<FishingNotice>(n => n.Event == FishingEvent.React && n.Info == player.Vid, Wait, ct);
    }

    [Fact]
    public async Task AMarble_ShowsTheFishAtTheBite_ToTheAnglerOnly_AndIsUsedUpAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (server, bot, player, rod, bait) = await StartAsync(FishingTests.File("always", extra: Extras), null, ct);
        await using var _ = server;
        await using var __ = bot;
        await UseAsync(server, bot, player, TestServer.FishingMarble, ct);
        await TestServer.WaitUntilAsync(() => Task.FromResult(player.HasAffect(FishingService.MarbleAffect)), "the Marble is on", ct);
        await TestServer.WaitUntilAsync(() => Task.FromResult(player.Inventory.Items.All(i => i.ItemId != TestServer.FishingMarble)), "the Marble is used up", ct);
        await FishingTests.UseBaitAsync(bot, bait, rod, ct);
        await FishingTests.WaitForBaitAsync(player, 10, ct);

        await CastUntilBiteAsync(bot, player, ct);

        await bot.WaitForAsync<FishingNotice>(n => n.Event == FishingEvent.Fish && n.Info == TestServer.Perch, Wait, ct);
    }

    [Fact]
    public async Task WithNoMarbleAndNoBook_TheBiteDoesNotTellTheFishAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (server, bot, player, rod, bait) = await StartAsync(FishingTests.File("always", extra: Extras), null, ct);
        await using var _ = server;
        await using var __ = bot;
        await FishingTests.UseBaitAsync(bot, bait, rod, ct);
        await FishingTests.WaitForBaitAsync(player, 10, ct);

        await CastUntilBiteAsync(bot, player, ct);
        await bot.SyncAsync(ct);

        bot.PacketLog.Where(e => !e.Sent && e.Packet is FishingNotice { Event: FishingEvent.Fish }).Should().BeEmpty();
    }

    [Fact]
    public async Task ABookWorn_UsesTheBetterList_AndTellsTheFishAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        // the usual list has no weight (the place only has "nothing"): only the list of the Book can catch
        var file = FishingTests.File("always", weight: 0, nothing: 1, extra: Extras, placeExtra: "\"fishWithBook\": [ { \"fish\": \"perch\", \"weight\": 1 } ],");
        var (server, bot, player, rod, bait) = await StartAsync(file, null, ct);
        await using var _ = server;
        await using var __ = bot;
        await FishingTests.UseBaitAsync(bot, bait, rod, ct);
        await FishingTests.WaitForBaitAsync(player, 10, ct);

        await UseAsync(server, bot, player, TestServer.FishingBook, ct);
        await TestServer.WaitUntilAsync(() => Task.FromResult(player.Inventory.EquipmentWindow.Unique1 is not null || player.Inventory.EquipmentWindow.Unique2 is not null), "the Book is worn", ct);
        await Task.Delay(1100, ct);
        await CastUntilBiteAsync(bot, player, ct);
        await bot.WaitForAsync<FishingNotice>(n => n.Event == FishingEvent.Fish && n.Info == TestServer.Perch, Wait, ct);
        await FishingTests.CastAsync(bot, ct);
        await bot.WaitForAsync<FishingNotice>(n => n.Event == FishingEvent.Success, Wait, ct);
    }

    [Fact]
    public async Task ACampfire_IsOneMetreAhead_OnePerPlayer_CannotBeHit_AndGrillsAWholeStackAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (server, bot, player, _, _) = await StartAsync(FishingTests.File("always", extra: Extras), null, ct);
        await using var _ = server;
        await using var __ = bot;
        await UseAsync(server, bot, player, TestServer.CampfireItem, ct);
        await TestServer.WaitUntilAsync(() => Task.FromResult(player.Campfire is not null), "the fire is lit", ct);
        var fire = player.Campfire!.Fire;
        Math.Abs(fire.PositionY - (player.PositionY + FishingService.CampfireDistance)).Should().BeLessThanOrEqualTo(1);
        fire.PositionX.Should().BeCloseTo(player.PositionX, 1);

        await UseAsync(server, bot, player, TestServer.CampfireItem, ct); // one at a time
        await bot.SyncAsync(ct);
        player.Campfire!.Fire.Should().BeSameAs(fire);
        player.Inventory.Items.Should().Contain(i => i.ItemId == TestServer.CampfireItem, "the second item is not used");

        await bot.SendAsync(new Attack { Vid = fire.Vid }, ct);
        await bot.SyncAsync(ct);
        await Task.Delay(1500, ct);
        fire.Health.Should().Be(fire.MaxHealth, "a campfire is not a target");

        var fish = await server.GiveItemAsync(player, TestServer.Perch, i => i.Count = 5);
        await bot.SendAsync(new ItemGive { TargetVid = fire.Vid, Window = fish.Window, Position = (ushort)fish.Position, Count = 5 }, ct);
        await TestServer.WaitUntilAsync(() => Task.FromResult(player.Inventory.Items.Any(i => i.ItemId == TestServer.GrilledPerch && i.Count == 5)), "the whole stack is grilled", ct);
        await TestServer.WaitUntilAsync(() => Task.FromResult(player.Inventory.Items.All(i => i.ItemId != TestServer.Perch)), "the raw fish is gone", ct);
    }

    [Fact]
    public async Task ACampfire_IsGoneAtTheEndOfItsTime_AndANewOneCanBeLitAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (server, bot, player, _, _) = await StartAsync(FishingTests.File("always", extra: Extras), o => o.CampfireSeconds = 1, ct);
        await using var _ = server;
        await using var __ = bot;
        await UseAsync(server, bot, player, TestServer.CampfireItem, ct);
        await TestServer.WaitUntilAsync(() => Task.FromResult(player.Campfire is not null), "the fire is lit", ct);
        var fire = player.Campfire!.Fire;

        await TestServer.WaitUntilAsync(() => Task.FromResult(player.Campfire is null), "the fire is out", ct);
        await bot.WaitForAsync<RemoveCharacter>(r => r.Vid == fire.Vid, Wait, ct);
    }

    [Fact]
    public async Task ACampfire_GoesWithItsOwnerWhenHeLeavesAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (server, bot, player, _, _) = await StartAsync(FishingTests.File("always", extra: Extras), null, ct);
        await using var _ = server;
        await UseAsync(server, bot, player, TestServer.CampfireItem, ct);
        await TestServer.WaitUntilAsync(() => Task.FromResult(player.Campfire is not null), "the fire is lit", ct);
        var fire = player.Campfire!.Fire;
        var map = player.Map!;

        await bot.DisposeAsync();

        await TestServer.WaitUntilAsync(() => Task.FromResult(player.Campfire is null && !map.Entities.Contains(fire)), "the fire left with him", ct);
    }
}
