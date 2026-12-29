using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Packets.Shop;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Packets;
using Pallasite.API.Packets.Refine;
using Pallasite.Game;
using Pallasite.Game.Persistence;
using Pallasite.Game.Persistence.Entities;
using Pallasite.Game.PlayerUtils;
using Pallasite.Game.World;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>A piece a monster drops comes with its bonuses, and keeps them (docs/design/item-bonuses.md)</summary>
public sealed class CreationBonusTests
{
    /// <summary>
    /// The other ways an item is made, each with an item that always draws: a chest, a quest's reward and /item give their
    /// sword a bonus; an NPC's sale and a refine do not
    /// </summary>
    [Fact]
    public async Task AChest_AQuestAndTheItemCommandDraw_AShopAndARefineDoNotAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer();
        await server.InitializeAsync();
        server.Services.GetRequiredService<IQuestManager>().RegisterQuest(typeof(QuestStateTests.CounterQuest));
        var (bot, character) = await server.EnterGameAsync("fontes", "Fontes", ct);
        await using var _b = bot;
        var player = (PlayerEntity)server.Player("Fontes");
        var items = server.Services.GetRequiredService<IItemManager>();
        items.GetItem(TestServer.Sword)!.MagicItemPercentage = 100; // this server's own copy of the item table
        var npc = server.SpawnMonster(TestServer.WildDog, player.PositionX + 100, player.PositionY);
        await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == npc.Vid, HeadlessClient.DefaultTimeout, ct);

        async Task<int> NextSwordBonusesAsync() =>
            (await bot.WaitForAsync<SetItem>(i => i.ItemId == TestServer.Sword, HeadlessClient.DefaultTimeout, ct))
            .Bonuses.Count(b => b.BonusId != 0);

        var box = await server.GiveItemAsync(player, TestServer.PrizeBox);
        await bot.SendAsync(new ItemUse { Window = box.Window, Position = (ushort)box.Position }, ct);
        (await NextSwordBonusesAsync()).Should().Be(1, "a chest");

        for (var i = 0; i < 5; i++) await bot.SendAsync(new ClickNpc { Vid = npc.Vid }, ct); // the fifth pays the sword
        (await NextSwordBonusesAsync()).Should().Be(1, "a quest's reward");

        await using (var scope = server.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
            db.PermissionUsers.Add(new PermUser { GroupId = PermGroup.OperatorGroup, PlayerId = character.Id });
            await db.SaveChangesAsync(ct);
        }

        await server.OnTheTickAsync(() => player.Groups.Add(PermGroup.OperatorGroup));
        await bot.ChatAsync($"/item {TestServer.Sword} 1", ct);
        (await NextSwordBonusesAsync()).Should().Be(1, "/item");

        var shop = new Shop(items, server.Services.GetRequiredService<ILogger<CreationBonusTests>>());
        shop.AddItem(TestServer.Sword, 1, 100);
        await server.OnTheTickAsync(() =>
        {
            player.AddPoint(EPoint.GOLD, 1_000);
            shop.Open(player, npc.Vid);
        });
        await bot.SendAsync(new ShopBuy { Position = 0, Count = 1 }, ct);
        (await NextSwordBonusesAsync()).Should().Be(0, "an NPC's sale");

        var result = items.GetItem(TestServer.RefineSword + 1)!;
        var percent = result.MagicItemPercentage;
        result.MagicItemPercentage = 100; // a row the tests share: put back below
        try
        {
            server.Services.GetRequiredService<RefineTables>().Blacksmiths.Add(TestServer.WildDog);
            var sword = await server.GiveItemAsync(player, TestServer.RefineSword);
            await server.GiveItemAsync(player, TestServer.RefineMaterial, s => s.Count = 5);
            await server.OnTheTickAsync(() => player.AddPoint(EPoint.GOLD, 30_000));
            player.RollInclusive = (min, _) => min; // works
            await bot.SendAsync(new ItemGive { TargetVid = npc.Vid, Window = sword.Window, Position = (ushort)sword.Position, Count = 1 }, ct);
            var offer = await bot.WaitForAsync<RefineInformation>(null, HeadlessClient.DefaultTimeout, ct);
            await bot.SendAsync(new RefineRequest { Position = offer.Position, Type = offer.Type }, ct);
            var refined = await bot.WaitForAsync<SetItem>(i => i.ItemId == TestServer.RefineSword + 1, HeadlessClient.DefaultTimeout, ct);
            refined.Bonuses.Should().OnlyContain(b => b.BonusId == 0, "a refine keeps what the item had");
        }
        finally
        {
            result.MagicItemPercentage = percent;
        }
    }

    [Theory]
    [InlineData(100, 1)] // the table of the tests has one weapon bonus, so one is all there can be
    [InlineData(0, 0)] // a kill group whose last column is 0 never gives any
    public async Task ADroppedSword_IsPickedUpAndThereAfterALoginWithItsBonusesAsync(int column, int bonuses)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer
        {
            MobDrops = $"Group\tDog\n{{\n\tMob\t{TestServer.WildDog}\n\tType\tkill\n\tkill_drop\t1\n\t1\t{TestServer.Sword}\t1\t1\t{column}\n}}\n"
        };
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("sorte", "Sorte", ct);
        var player = server.Player("Sorte");
        var dog = server.SpawnMonster(TestServer.WildDog, player.PositionX + 100, player.PositionY);
        await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == dog.Vid, HeadlessClient.DefaultTimeout, ct);
        await TestServer.KillAsync(bot, player, dog, ct);
        var ground = await bot.WaitForAsync<GroundItemAdd>(g => g.ItemId == TestServer.Sword, HeadlessClient.DefaultTimeout, ct);

        await bot.SendAsync(new ItemPickup { Vid = ground.Vid }, ct);
        var picked = await bot.WaitForAsync<SetItem>(i => i.ItemId == TestServer.Sword, HeadlessClient.DefaultTimeout, ct);

        picked.Bonuses.Count(b => b.BonusId != 0).Should().Be(bonuses);
        var drawn = picked.Bonuses.Select(b => (b.BonusId, b.Value)).ToArray();

        await bot.DisposeAsync();
        await server.WaitForTheSessionToEndAsync("sorte", ct);
        await server.Services.GetRequiredService<WriteBehindQueue>().FlushAsync();
        var (again, _) = await server.EnterGameAsync("sorte", "Sorte", ct);
        await using var _a = again;
        var back = await again.WaitForAsync<SetItem>(i => i.ItemId == TestServer.Sword, HeadlessClient.DefaultTimeout, ct);
        back.Bonuses.Select(b => (b.BonusId, b.Value)).Should().Equal(drawn);
    }
}
