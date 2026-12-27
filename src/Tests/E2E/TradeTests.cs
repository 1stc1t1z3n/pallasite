using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Combat;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.World;
using Pallasite.API.Packets;
using Pallasite.API.Packets.Exchange;
using Pallasite.Game;
using Pallasite.API.Packets.QuickBar;
using Pallasite.Game.Packets.General;
using Pallasite.Game.Persistence;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>The trade window (docs/design/trades.md) with two bots</summary>
public sealed class TradeTests(TestServer server) : IClassFixture<TestServer>
{
    private static readonly TimeSpan Timeout = HeadlessClient.DefaultTimeout;

    private async Task<(HeadlessClient Bot, IPlayerEntity Player)> EnterAsync(string name, CancellationToken ct)
    {
        var (bot, _) = await server.EnterGameAsync(name.ToLowerInvariant(), name, ct);
        return (bot, server.Player(name));
    }

    private static async Task OpenAsync(HeadlessClient a, IPlayerEntity pa, HeadlessClient b, IPlayerEntity pb,
        CancellationToken ct)
    {
        await a.WaitForAsync<SpawnCharacter>(s => s.Vid == pb.Vid, Timeout, ct);
        await b.WaitForAsync<SpawnCharacter>(s => s.Vid == pa.Vid, Timeout, ct);
        await a.SendAsync(new ExchangeRequest { Action = ExchangeAction.Start, Arg1 = pb.Vid }, ct);
        await a.WaitForAsync<ExchangeReply>(r => r.Event == ExchangeEvent.Start && r.Arg1 == pb.Vid, Timeout, ct);
        await b.WaitForAsync<ExchangeReply>(r => r.Event == ExchangeEvent.Start && r.Arg1 == pa.Vid, Timeout, ct);
    }

    [Fact]
    public async Task AMarkedScroll_ArrivesWithItsMarkAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (a, pa) = await EnterAsync("TrocaM1", ct);
        await using var _a = a;
        var (b, pb) = await EnterAsync("TrocaM2", ct);
        await using var _b = b;
        var mark = new[] { Pallasite.Game.World.Entities.PlayerEntity.ScrollMarkSign, 409600 + 1_000, 896000 + 2_000 };
        await server.GiveItemAsync(pa, TestServer.ReturnScroll, i => i.Sockets = [.. mark]);
        var scroll = await a.WaitForAsync<SetItem>(i => i.ItemId == TestServer.ReturnScroll, Timeout, ct);
        await OpenAsync(a, pa, b, pb, ct);

        await a.SendAsync(new ExchangeRequest { Action = ExchangeAction.ItemAdd, Slot = 0, Window = scroll.Window, Cell = scroll.Position }, ct);
        await b.WaitForAsync<ExchangeReply>(r => r.Event == ExchangeEvent.ItemAdd && r.IsMe == 0 && r.Arg1 == TestServer.ReturnScroll, Timeout, ct);
        await a.SendAsync(new ExchangeRequest { Action = ExchangeAction.Accept }, ct);
        await b.WaitForAsync<ExchangeReply>(r => r.Event == ExchangeEvent.Accept && r.Arg1 == 1, Timeout, ct);
        await b.SendAsync(new ExchangeRequest { Action = ExchangeAction.Accept }, ct);
        await b.WaitForAsync<ExchangeReply>(r => r.Event == ExchangeEvent.End, Timeout, ct);
        await b.WaitForAsync<SetItem>(i => i.ItemId == TestServer.ReturnScroll, Timeout, ct);
        await a.SyncAsync(ct);

        await server.OnTheTickAsync(() => pa.Inventory.Items.Should().BeEmpty());
        await server.OnTheTickAsync(() => pb.Inventory.Items.Single(i => i.ItemId == TestServer.ReturnScroll).Sockets.Should().Equal(mark));
    }

    [Fact]
    public async Task ItemsAndYang_BothWays_AreThereAfterLoggingBackInAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (a, pa) = await EnterAsync("Troca1", ct);
        var (b, pb) = await EnterAsync("Troca2", ct);
        await server.OnTheTickAsync(() =>
        {
            pa.SetPoint(EPoint.GOLD, 1_000);
            pb.SetPoint(EPoint.GOLD, 400);
        });
        await server.GiveItemAsync(pa, TestServer.Sword);
        var sword = await a.WaitForAsync<SetItem>(i => i.ItemId == TestServer.Sword, Timeout, ct);
        await server.GiveItemAsync(pb, TestServer.AddBonus);
        var bonus = await b.WaitForAsync<SetItem>(i => i.ItemId == TestServer.AddBonus, Timeout, ct);
        await OpenAsync(a, pa, b, pb, ct);

        await a.SendAsync(new ExchangeRequest { Action = ExchangeAction.ItemAdd, Slot = 0, Window = sword.Window, Cell = sword.Position }, ct);
        await b.WaitForAsync<ExchangeReply>(r => r.Event == ExchangeEvent.ItemAdd && r.IsMe == 0 && r.Arg1 == TestServer.Sword, Timeout, ct);
        await b.SendAsync(new ExchangeRequest { Action = ExchangeAction.ItemAdd, Slot = 5, Window = bonus.Window, Cell = bonus.Position }, ct);
        await a.WaitForAsync<ExchangeReply>(r => r.Event == ExchangeEvent.ItemAdd && r.IsMe == 0 && r.Arg1 == TestServer.AddBonus, Timeout, ct);
        await a.SendAsync(new ExchangeRequest { Action = ExchangeAction.GoldAdd, Arg1 = 300 }, ct);
        await b.WaitForAsync<ExchangeReply>(r => r.Event == ExchangeEvent.GoldAdd && r.IsMe == 0 && r.Arg1 == 300, Timeout, ct);
        await a.SendAsync(new ExchangeRequest { Action = ExchangeAction.Accept }, ct);
        await b.WaitForAsync<ExchangeReply>(r => r.Event == ExchangeEvent.Accept && r.Arg1 == 1, Timeout, ct);
        await b.SendAsync(new ExchangeRequest { Action = ExchangeAction.Accept }, ct);
        await a.WaitForAsync<ExchangeReply>(r => r.Event == ExchangeEvent.End, Timeout, ct);
        await b.WaitForAsync<ExchangeReply>(r => r.Event == ExchangeEvent.End, Timeout, ct);
        await b.WaitForAsync<SetItem>(i => i.ItemId == TestServer.Sword, Timeout, ct);
        await a.SyncAsync(ct);

        await server.OnTheTickAsync(() => pa.Inventory.Items.Select(x => x.ItemId).Should().Equal(TestServer.AddBonus));
        await server.OnTheTickAsync(() => pb.Inventory.Items.Select(x => x.ItemId).Should().Equal(TestServer.Sword));
        (pa.GetPoint(EPoint.GOLD), pb.GetPoint(EPoint.GOLD)).Should().Be((700u, 700u));

        // what the database has: both log out and back in
        await a.DisposeAsync();
        await b.DisposeAsync();
        await TestServer.WaitUntilAsync(() => Task.FromResult(server.World.GetPlayer("Troca1") is null &&
                                                              server.World.GetPlayer("Troca2") is null),
            "both left the world", ct);
        await server.Services.GetRequiredService<WriteBehindQueue>().FlushAsync();
        var (a2, pa2) = await EnterAsync("Troca1", ct);
        await using var _ = a2;
        var (b2, pb2) = await EnterAsync("Troca2", ct);
        await using var __ = b2;
        await server.OnTheTickAsync(() => pa2.Inventory.Items.Select(x => x.ItemId).Should().Equal(TestServer.AddBonus));
        await server.OnTheTickAsync(() => pb2.Inventory.Items.Select(x => x.ItemId).Should().Equal(TestServer.Sword));
        (pa2.GetPoint(EPoint.GOLD), pb2.GetPoint(EPoint.GOLD)).Should().Be((700u, 700u));
    }

    [Fact]
    public async Task TooFarApart_TheTradeEnds_NothingMovesAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (a, pa) = await EnterAsync("Troca3", ct);
        await using var _ = a;
        var (b, pb) = await EnterAsync("Troca4", ct);
        await using var __ = b;
        await server.GiveItemAsync(pa, TestServer.Sword);
        var sword = await a.WaitForAsync<SetItem>(i => i.ItemId == TestServer.Sword, Timeout, ct);
        await OpenAsync(a, pa, b, pb, ct);
        await a.SendAsync(new ExchangeRequest { Action = ExchangeAction.ItemAdd, Slot = 0, Window = sword.Window, Cell = sword.Position }, ct);
        await a.WaitForAsync<ExchangeReply>(r => r.Event == ExchangeEvent.ItemAdd && r.IsMe == 1, Timeout, ct);

        await server.OnTheTickAsync(() => ((Pallasite.Game.World.Entities.PlayerEntity)pb).PositionX += 1_000);

        await a.WaitForAsync<ChatOutcoming>(c => c.Message == Texts.Trade.CancelledTooFar.Format(Language.Pt), Timeout, ct);
        await a.WaitForAsync<ExchangeReply>(r => r.Event == ExchangeEvent.End, Timeout, ct);
        await b.WaitForAsync<ExchangeReply>(r => r.Event == ExchangeEvent.End, Timeout, ct);
        await server.OnTheTickAsync(() => pa.Inventory.Items.Should().ContainSingle(i => i.ItemId == TestServer.Sword));
        await server.OnTheTickAsync(() => pb.Inventory.Items.Should().BeEmpty());
    }

    [Fact]
    public async Task TheOtherLeaves_TheTradeEnds_AndTheItemStaysAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (a, pa) = await EnterAsync("Troca5", ct);
        await using var _ = a;
        var (b, pb) = await EnterAsync("Troca6", ct);
        await server.GiveItemAsync(pa, TestServer.Sword);
        var sword = await a.WaitForAsync<SetItem>(i => i.ItemId == TestServer.Sword, Timeout, ct);
        await OpenAsync(a, pa, b, pb, ct);
        await a.SendAsync(new ExchangeRequest { Action = ExchangeAction.ItemAdd, Slot = 0, Window = sword.Window, Cell = sword.Position }, ct);
        await a.SendAsync(new ExchangeRequest { Action = ExchangeAction.Accept }, ct);
        await a.WaitForAsync<ExchangeReply>(r => r.Event == ExchangeEvent.Accept && r.IsMe == 1, Timeout, ct);

        await b.DisposeAsync(); // the connection closes

        await a.WaitForAsync<ChatOutcoming>(c => c.Message == "A troca foi cancelada: Troca6 saiu.", Timeout, ct);
        await a.WaitForAsync<ExchangeReply>(r => r.Event == ExchangeEvent.End, Timeout, ct);
        await server.OnTheTickAsync(() => pa.Inventory.Items.Should().ContainSingle(i => i.ItemId == TestServer.Sword));
        await server.Services.GetRequiredService<WriteBehindQueue>().FlushAsync();
    }

    [Fact]
    public async Task AnItemInTheWindow_CannotBeUsedAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (a, pa) = await EnterAsync("Troca7", ct);
        await using var _ = a;
        var (b, pb) = await EnterAsync("Troca8", ct);
        await using var __ = b;
        await server.GiveItemAsync(pa, TestServer.SpeedPotion);
        var potion = await a.WaitForAsync<SetItem>(i => i.ItemId == TestServer.SpeedPotion, Timeout, ct);
        await OpenAsync(a, pa, b, pb, ct);
        await a.SendAsync(new ExchangeRequest { Action = ExchangeAction.ItemAdd, Slot = 0, Window = potion.Window, Cell = potion.Position }, ct);
        await a.WaitForAsync<ExchangeReply>(r => r.Event == ExchangeEvent.ItemAdd && r.IsMe == 1, Timeout, ct);

        await a.SendAsync(new ItemUse { Window = potion.Window, Position = potion.Position }, ct);
        await a.SyncAsync(ct);
        await server.OnTheTickAsync(() => pa.Inventory.Items.Should().ContainSingle(i => i.ItemId == TestServer.SpeedPotion, "it is in the window"));

        await a.SendAsync(new ExchangeRequest { Action = ExchangeAction.ItemDel, Arg1 = 0 }, ct);
        await a.WaitForAsync<ExchangeReply>(r => r.Event == ExchangeEvent.ItemDel && r.IsMe == 1, Timeout, ct);
        await a.SendAsync(new ItemUse { Window = potion.Window, Position = potion.Position }, ct);
        await server.WaitOnTheTickAsync(() => pa.Inventory.Items.All(i => i.ItemId != TestServer.SpeedPotion),
            "the potion is used up once it is out of the window", ct);
    }

    [Fact]
    public async Task YangSetToZero_TakesTheOfferBack_AndTheOtherSeesItAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (a, pa) = await EnterAsync("Troca9", ct);
        await using var _ = a;
        var (b, pb) = await EnterAsync("Troca10", ct);
        await using var __ = b;
        await server.OnTheTickAsync(() => pa.SetPoint(EPoint.GOLD, 500));
        await OpenAsync(a, pa, b, pb, ct);

        await a.SendAsync(new ExchangeRequest { Action = ExchangeAction.GoldAdd, Arg1 = 300 }, ct);
        await b.WaitForAsync<ExchangeReply>(r => r.Event == ExchangeEvent.GoldAdd && r.IsMe == 0 && r.Arg1 == 300, Timeout, ct);
        await a.SendAsync(new ExchangeRequest { Action = ExchangeAction.GoldAdd, Arg1 = 0 }, ct);

        await b.WaitForAsync<ExchangeReply>(r => r.Event == ExchangeEvent.GoldAdd && r.IsMe == 0 && r.Arg1 == 0, Timeout, ct);
        await a.WaitForAsync<ExchangeReply>(r => r.Event == ExchangeEvent.GoldAdd && r.IsMe == 1 && r.Arg1 == 0, Timeout, ct);
    }

    [Fact]
    public async Task AnItemThatLeavesInATrade_TakesItsShortcutWithItAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (a, pa) = await EnterAsync("Troca11", ct);
        await using var _ = a;
        var (b, pb) = await EnterAsync("Troca12", ct);
        await using var __ = b;
        await server.GiveItemAsync(pa, TestServer.Sword);
        var sword = await a.WaitForAsync<SetItem>(i => i.ItemId == TestServer.Sword, Timeout, ct);
        await a.SendAsync(new QuickBarAdd { Position = 3, Slot = new QuickSlot { Type = 1, Position = (byte)sword.Position } }, ct);
        await a.WaitForAsync<QuickBarAddOut>(q => q.Position == 3, Timeout, ct);
        await OpenAsync(a, pa, b, pb, ct);

        await a.SendAsync(new ExchangeRequest { Action = ExchangeAction.ItemAdd, Slot = 0, Window = sword.Window, Cell = sword.Position }, ct);
        await a.WaitForAsync<ExchangeReply>(r => r.Event == ExchangeEvent.ItemAdd && r.IsMe == 1, Timeout, ct);
        await a.SendAsync(new ExchangeRequest { Action = ExchangeAction.Accept }, ct);
        await b.SendAsync(new ExchangeRequest { Action = ExchangeAction.Accept }, ct);

        await a.WaitForAsync<QuickBarRemoveOut>(q => q.Position == 3, Timeout, ct);
        pa.QuickSlotBar.Slots[3].Should().BeNull("the item is gone from the bag");
    }

    [Fact]
    public async Task WithoutRoomInABag_TheTradeStaysOpen_NothingMoves_AndTheAcceptancesAreTakenBackAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (a, pa) = await EnterAsync("Troca13", ct);
        await using var _ = a;
        var (b, pb) = await EnterAsync("Troca14", ct);
        await using var __ = b;
        await server.GiveItemAsync(pa, TestServer.Sword);
        var sword = await a.WaitForAsync<SetItem>(i => i.ItemId == TestServer.Sword, Timeout, ct);
        await server.OnTheTickAsync(async () =>
        {
            for (var i = 0; i < pb.Inventory.Size; i++)
            {
                var filler = new ItemInstance { ItemId = TestServer.SpeedPotion, Count = 1, PlayerId = pb.Player.Id };
                if (!await pb.Inventory.PlaceItemAsync(filler)) break;
            }
        });
        await OpenAsync(a, pa, b, pb, ct);
        await a.SendAsync(new ExchangeRequest { Action = ExchangeAction.ItemAdd, Slot = 0, Window = sword.Window, Cell = sword.Position }, ct);
        await a.WaitForAsync<ExchangeReply>(r => r.Event == ExchangeEvent.ItemAdd && r.IsMe == 1, Timeout, ct);

        await a.SendAsync(new ExchangeRequest { Action = ExchangeAction.Accept }, ct);
        await b.SendAsync(new ExchangeRequest { Action = ExchangeAction.Accept }, ct);

        await a.WaitForAsync<ChatOutcoming>(m => m.Message.Contains("não tem espaço", StringComparison.Ordinal) ||
                                                 m.Message.Contains("has no room", StringComparison.Ordinal), Timeout, ct);
        await server.OnTheTickAsync(() => pa.Inventory.Items.Should().ContainSingle(i => i.ItemId == TestServer.Sword));
        await a.SendAsync(new ExchangeRequest { Action = ExchangeAction.ItemDel, Arg1 = 0 }, ct);
        await a.WaitForAsync<ExchangeReply>(r => r.Event == ExchangeEvent.ItemDel && r.IsMe == 1, Timeout, ct); // still a window
    }

    [Fact]
    public async Task ARefusedTrade_CannotBeOpened_UntilTheOptionIsOffAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (a, pa) = await EnterAsync("Troca15", ct);
        await using var _ = a;
        var (b, pb) = await EnterAsync("Troca16", ct);
        await using var __ = b;
        await a.WaitForAsync<SpawnCharacter>(s => s.Vid == pb.Vid, Timeout, ct);
        await b.ChatAsync("/refuse_trade", ct);
        await b.SyncAsync(ct);

        await a.SendAsync(new ExchangeRequest { Action = ExchangeAction.Start, Arg1 = pb.Vid }, ct);
        await a.WaitForAsync<ChatOutcoming>(m => m.Message.Contains("Troca16", StringComparison.Ordinal) &&
                                                 (m.Message.Contains("não aceita", StringComparison.Ordinal) ||
                                                  m.Message.Contains("does not accept", StringComparison.Ordinal)), Timeout, ct);

        await b.ChatAsync("/refuse_trade", ct);
        await b.SyncAsync(ct);
        await Task.Delay(1100, ct); // one trade opened a second at most
        await a.SendAsync(new ExchangeRequest { Action = ExchangeAction.Start, Arg1 = pb.Vid }, ct);
        await a.WaitForAsync<ExchangeReply>(r => r.Event == ExchangeEvent.Start && r.Arg1 == pb.Vid, Timeout, ct);
    }

    /// <summary>Within <c>Game:Portals:FightSeconds</c> of a hit given or taken, by the one who asks or by the other, no trade opens; after it, it does</summary>
    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public async Task RightAfterAHit_TheTradeWaitsAsync(bool given, bool byTheAsker)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var quick = new TestServer { GameSettings = o => o.Portals.FightSeconds = 3 };
        await quick.InitializeAsync();
        var (a, _) = await quick.EnterGameAsync("pede", "Pede", ct);
        await using var _a = a;
        var (b, _) = await quick.EnterGameAsync("outro", "Outro", ct);
        await using var _b = b;
        var (pa, pb) = ((PlayerEntity)quick.Player("Pede"), (PlayerEntity)quick.Player("Outro"));
        await a.WaitForAsync<SpawnCharacter>(s => s.Vid == pb.Vid, Timeout, ct);
        var fighter = byTheAsker ? pa : pb;
        var dog = quick.SpawnMonster(TestServer.WildDog, fighter.PositionX + 100, fighter.PositionY);
        await quick.OnTheTickAsync(() =>
        {
            if (given) dog.Damage(fighter, EDamageType.NORMAL, 1_000_000); // dead: it does not hit back
            else fighter.Damage(dog, EDamageType.NORMAL, 1);
        });

        await a.SendAsync(new ExchangeRequest { Action = ExchangeAction.Start, Arg1 = pb.Vid }, ct);

        var refusal = byTheAsker ? Texts.Refusal.Fight.Format(pa.Language) : Texts.Trade.OtherCannotTradeNow.Format(pa.Language, "Outro");
        await a.WaitForAsync<ChatOutcoming>(c => c.Message == refusal, Timeout, ct);
        await server.OnTheTickAsync(() => (pa.Trade, pb.Trade).Should().Be((null, null)));
        await quick.OnTheTickAsync(() => { if (!dog.Dead) dog.Die(); });
        await TestServer.WaitUntilAsync(() => Task.FromResult(!pa.InFight(3) && !pb.InFight(3)), "the wait is over", ct);
        await a.SendAsync(new ExchangeRequest { Action = ExchangeAction.Start, Arg1 = pb.Vid }, ct);
        await a.WaitForAsync<ExchangeReply>(r => r.Event == ExchangeEvent.Start && r.Arg1 == pb.Vid, Timeout, ct);
    }
}
