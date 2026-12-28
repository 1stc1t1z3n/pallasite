using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Combat;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Packets;
using Pallasite.API.Packets.Exchange;
using Pallasite.API.Packets.PrivateShop;
using Pallasite.Game;
using Pallasite.Game.Extensions;
using Pallasite.Game.Persistence;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>A character with a negative rank dies and leaves items on the ground (CG-04, docs/design/pvp-modes.md)</summary>
public sealed class DeathItemsTests
{
    private static async Task<TestServer> StartAsync()
    {
        // the seed table has five levels; every roll of the bag wins, and none of what is worn
        var server = new TestServer { GameSettings = o => o.Death.Items = new DeathItemsOptions { MinLevel = 1, Bands = [new DeathItemsBand(-1, 100, 10, 0, 0)] } };
        await server.InitializeAsync();
        return server;
    }

    private static async Task<(HeadlessClient Bot, PlayerEntity Player, MonsterEntity Dog)> EnterAsync(TestServer server, string name, CancellationToken ct)
    {
        var (bot, _) = await server.EnterGameAsync(name.ToLowerInvariant(), name, ct);
        var player = (PlayerEntity)server.Player(name);
        var dog = server.SpawnMonster(TestServer.WildDog, player.PositionX + 100, player.PositionY);
        await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == dog.Vid, HeadlessClient.DefaultTimeout, ct);
        await server.OnTheTickAsync(() => player.RollInclusive = (min, max) => max == 10_000 ? 1 : min < 0 ? 0 : max);
        return (bot, player, dog);
    }

    private static Task DieAsync(TestServer server, PlayerEntity player, MonsterEntity dog) =>
        server.OnTheTickAsync(() => player.Damage(dog, EDamageType.NORMAL, 1_000_000));

    private static async Task<List<Guid>> RowsAsync(TestServer server, uint player, CancellationToken ct)
    {
        await using var scope = server.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<GameDbContext>().Items.AsNoTracking().Where(i => i.PlayerId == player).Select(i => i.Id).ToListAsync(ct);
    }

    /// <summary>Warned at the rank, then dead: the sword leaves the bag, lies on the ground, is named, and somebody else picks it up; the item that may not be dropped stays</summary>
    [Fact]
    public async Task ANegativeRank_LosesAnItem_KeepsTheProtectedOne_AndAnybodyPicksItUpAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync();
        var (bot, player, dog) = await EnterAsync(server, "Fora", ct);
        await using var _b = bot;
        var (other, _) = await server.EnterGameAsync("passante", "Passante", ct);
        await using var _o = other;
        var sword = await server.GiveItemAsync(player, TestServer.Sword);
        var kept = await server.GiveItemAsync(player, TestServer.NoDropItem);
        await server.OnTheTickAsync(() => player.AddAlignment(-50_000));
        await bot.WaitForAsync<ChatOutcoming>(c => c.Message == Texts.Combat.RankNegative.Format(player.Language, 1), HeadlessClient.DefaultTimeout, ct);

        await DieAsync(server, player, dog);

        var ground = await other.WaitForAsync<GroundItemAdd>(g => g.ItemId == TestServer.Sword, HeadlessClient.DefaultTimeout, ct);
        await bot.WaitForAsync<ChatOutcoming>(c => c.Message.StartsWith("Perdeste com a morte: ", StringComparison.Ordinal), HeadlessClient.DefaultTimeout, ct);
        var rows = await RowsAsync(server, player.Player.Id, ct);
        rows.Should().NotContain(sword.Id).And.Contain(kept.Id);
        bot.PacketLog.Select(e => e.Packet).OfType<GroundItemAdd>().Should().ContainSingle();

        await other.SendAsync(new ItemPickup { Vid = ground.Vid }, ct);
        await other.WaitForAsync<SetItem>(i => i.ItemId == TestServer.Sword, HeadlessClient.DefaultTimeout, ct);
    }

    /// <summary>With no list of guard items Lucy's Ring, worn, falls in place of everything else</summary>
    [Fact]
    public async Task AWornLucysRing_FallsInPlaceOfTheOthersAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        // every roll of the bag and of what is worn wins
        await using var server = new TestServer { GameSettings = o => o.Death.Items = new DeathItemsOptions { MinLevel = 1, Bands = [new DeathItemsBand(-1, 100, 10, 100, 10)] } };
        await server.InitializeAsync();
        var (bot, player, dog) = await EnterAsync(server, "Lucia", ct);
        await using var _b = bot;
        await server.GiveItemAsync(player, TestServer.LucyRing);
        var bag = await bot.WaitForAsync<SetItem>(i => i.ItemId == TestServer.LucyRing, HeadlessClient.DefaultTimeout, ct);
        await bot.SendAsync(new ItemUse { Window = bag.Window, Position = bag.Position }, ct);
        await bot.WaitForAsync<SetItem>(i => i.ItemId == TestServer.LucyRing && i.Position != bag.Position, HeadlessClient.DefaultTimeout, ct);
        var sword = await server.GiveItemAsync(player, TestServer.Sword);
        await server.OnTheTickAsync(() => player.Player.Alignment = -50_000);

        await DieAsync(server, player, dog);

        await bot.WaitForAsync<GroundItemAdd>(g => g.ItemId == TestServer.LucyRing, HeadlessClient.DefaultTimeout, ct);
        bot.PacketLog.Select(e => e.Packet).OfType<GroundItemAdd>().Should().ContainSingle();
        (await RowsAsync(server, player.Player.Id, ct)).Should().Equal(sword.Id);
    }

    /// <summary>His own shop is open: what is for sale stays, the other item falls</summary>
    [Fact]
    public async Task WithHisOwnShopOpen_OnlyWhatIsForSaleStaysAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync();
        var (bot, player, dog) = await EnterAsync(server, "Lojista", ct);
        await using var _b = bot;
        var forSale = await server.GiveItemAsync(player, TestServer.Sword);
        var cell = await bot.WaitForAsync<SetItem>(i => i.ItemId == TestServer.Sword, HeadlessClient.DefaultTimeout, ct);
        await server.GiveItemAsync(player, TestServer.AddBonus);
        await server.OnTheTickAsync(() => player.Player.Alignment = -50_000);
        await bot.SendAsync(new MyShopBuild
        {
            Sign = "Espadas", Items = [new MyShopItem { ItemId = cell.ItemId, Count = 1, Window = cell.Window, Position = cell.Position, Price = 300 }]
        }, ct);
        await bot.WaitForAsync<ShopSign>(s => s.Vid == player.Vid && s.Sign == "Espadas", HeadlessClient.DefaultTimeout, ct);

        await DieAsync(server, player, dog);

        await bot.WaitForAsync<GroundItemAdd>(g => g.ItemId == TestServer.AddBonus, HeadlessClient.DefaultTimeout, ct);
        bot.PacketLog.Select(e => e.Packet).OfType<GroundItemAdd>().Should().ContainSingle();
        (await RowsAsync(server, player.Player.Id, ct)).Should().Equal(forSale.Id);
    }

    /// <summary>The database refuses the deletes: nothing falls, the connection is closed, and the next login has the item</summary>
    [Fact]
    public async Task ARefusedUnit_LosesNothingAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync();
        var (bot, player, dog) = await EnterAsync(server, "Recusa", ct);
        var sword = await server.GiveItemAsync(player, TestServer.Sword);
        await server.OnTheTickAsync(() => player.Player.Alignment = -50_000);
        server.Services.GetRequiredService<WriteBehindQueue>().RetryBaseDelay = TimeSpan.FromMilliseconds(1); // the five attempts, then the dead letter
        await using (var scope = server.Services.CreateAsyncScope())
            await scope.ServiceProvider.GetRequiredService<GameDbContext>().Database.ExecuteSqlRawAsync("CREATE TRIGGER refuse_loss BEFORE DELETE ON Items BEGIN SELECT RAISE(ABORT, 'refused'); END;", ct);

        await DieAsync(server, player, dog);

        await TestServer.WaitUntilAsync(() => Task.FromResult(server.World.GetPlayer("Recusa") is null), "the session ends", ct);
        bot.PacketLog.Select(e => e.Packet).OfType<GroundItemAdd>().Should().BeEmpty();
        await bot.DisposeAsync();
        var (back, _) = await server.EnterGameAsync("recusa", "Recusa", ct);
        await using var _k = back;
        await server.OnTheTickAsync(() => server.Player("Recusa").Inventory.Items.Should().ContainSingle(i => i.Id == sword.Id));
        back.PacketLog.Select(e => e.Packet).OfType<GroundItemAdd>().Should().BeEmpty();
    }

    /// <summary>The connection goes in the same step as the death: the sword falls once and is not in the bag at the next login</summary>
    [Fact]
    public async Task AConnectionLostAtTheDeath_NeitherSavesNorDoublesAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync();
        var (bot, player, dog) = await EnterAsync(server, "Foge", ct);
        var (other, _) = await server.EnterGameAsync("testemunha", "Testemunha", ct);
        await using var _o = other;
        await server.GiveItemAsync(player, TestServer.Sword);
        await server.OnTheTickAsync(() =>
        {
            player.Player.Alignment = -50_000;
            player.Damage(dog, EDamageType.NORMAL, 1_000_000);
            player.Connection.Close();
        });
        await bot.DisposeAsync();

        await other.WaitForAsync<GroundItemAdd>(g => g.ItemId == TestServer.Sword, HeadlessClient.DefaultTimeout, ct);
        var (back, _) = await server.EnterGameAsync("foge", "Foge", ct);
        await using var _k = back;
        await server.OnTheTickAsync(() => server.Player("Foge").Inventory.Items.Should().NotContain(i => i.ItemId == TestServer.Sword));
        other.PacketLog.Select(e => e.Packet).OfType<GroundItemAdd>().Should().ContainSingle(g => g.ItemId == TestServer.Sword);
    }

    /// <summary>A trade is open: the death closes it on both sides, and what he had offered falls as the rest of the bag does</summary>
    [Fact]
    public async Task WithATradeOpen_TheTradeCloses_AndWhatHeOfferedFallsTooAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync();
        var (bot, player, dog) = await EnterAsync(server, "Troca", ct);
        await using var _b = bot;
        var (other, _) = await server.EnterGameAsync("parceiro", "Parceiro", ct);
        await using var _o = other;
        var partner = server.Player("Parceiro");
        await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == partner.Vid, HeadlessClient.DefaultTimeout, ct);
        await server.GiveItemAsync(player, TestServer.Sword);
        var cell = await bot.WaitForAsync<SetItem>(i => i.ItemId == TestServer.Sword, HeadlessClient.DefaultTimeout, ct);
        await server.OnTheTickAsync(() => player.Player.Alignment = -50_000);
        await bot.SendAsync(new ExchangeRequest { Action = ExchangeAction.Start, Arg1 = partner.Vid }, ct);
        await bot.WaitForAsync<ExchangeReply>(r => r.Event == ExchangeEvent.Start, HeadlessClient.DefaultTimeout, ct);
        await bot.SendAsync(new ExchangeRequest { Action = ExchangeAction.ItemAdd, Slot = 0, Window = cell.Window, Cell = cell.Position }, ct);
        await other.WaitForAsync<ExchangeReply>(r => r.Event == ExchangeEvent.ItemAdd && r.Arg1 == TestServer.Sword, HeadlessClient.DefaultTimeout, ct);

        await DieAsync(server, player, dog);

        await bot.WaitForAsync<ExchangeReply>(r => r.Event == ExchangeEvent.End, HeadlessClient.DefaultTimeout, ct);
        await other.WaitForAsync<ExchangeReply>(r => r.Event == ExchangeEvent.End, HeadlessClient.DefaultTimeout, ct);
        await other.WaitForAsync<GroundItemAdd>(g => g.ItemId == TestServer.Sword, HeadlessClient.DefaultTimeout, ct);
        (await RowsAsync(server, player.Player.Id, ct)).Should().BeEmpty();
        await server.OnTheTickAsync(() => partner.Inventory.Items.Should().BeEmpty());
        other.PacketLog.Select(e => e.Packet).OfType<GroundItemAdd>().Should().ContainSingle();
    }
}
