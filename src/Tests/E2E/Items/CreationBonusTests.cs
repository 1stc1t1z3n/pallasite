using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Packets.Shop;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Items;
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

/// <summary>A piece a monster drops comes with its bonuses, and keeps them (docs/design/items/item-bonuses.md)</summary>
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
        foreach (var (command, line) in new[] { ("item", $"/item {TestServer.Sword} 1"), ("give", $"/give Fontes {TestServer.Sword} 1") })
        {
            await bot.ChatAsync(line, ct);
            var given = await bot.WaitForAsync<SetItem>(i => i.ItemId == TestServer.Sword, HeadlessClient.DefaultTimeout, ct);
            var bonus = given.Bonuses.Should().ContainSingle(b => b.BonusId != 0, line).Which;
            await GmCommandChangeTests.SaysAsync(server, command, $"given item {TestServer.Sword} x1 with {(EApplyType)bonus.BonusId} {bonus.Value}", ct);
        }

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

    /// <summary>
    /// The average and skill damage: an NPC's sale makes them, the staff's line says them, and a negative pair goes to the
    /// client signed and is the same after a login
    /// </summary>
    [Fact]
    public async Task AWeaponOfTheFamilies_IsMadeWithItsPair_AndKeepsItSignedAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer();
        await server.InitializeAsync();
        var (bot, character) = await server.EnterGameAsync("media", "Media", ct);
        var player = server.Player("Media");
        var npc = server.SpawnMonster(TestServer.WildDog, player.PositionX + 100, player.PositionY);
        await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == npc.Vid, HeadlessClient.DefaultTimeout, ct);
        var shop = new Shop(server.Services.GetRequiredService<IItemManager>(),
            server.Services.GetRequiredService<ILogger<CreationBonusTests>>());
        shop.AddItem(TestServer.DamageSword, 1, 100);
        await server.OnTheTickAsync(() =>
        {
            player.AddPoint(EPoint.GOLD, 1_000);
            shop.Open((PlayerEntity)player, npc.Vid);
        });

        async Task<SetItem> NextAsync() =>
            await bot.WaitForAsync<SetItem>(i => i.ItemId == TestServer.DamageSword, HeadlessClient.DefaultTimeout, ct);
        static void IsAPair(SetItem item) => item.Bonuses.Where(b => b.BonusId != 0).Should().NotBeEmpty().And.OnlyContain(b =>
            b.BonusId == (byte)EApplyType.NORMAL_HIT_DAMAGE_BONUS || b.BonusId == (byte)EApplyType.SKILL_DAMAGE_BONUS);

        await bot.SendAsync(new ShopBuy { Position = 0, Count = 1 }, ct);
        IsAPair(await NextAsync());

        await using (var scope = server.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
            db.PermissionUsers.Add(new PermUser { GroupId = PermGroup.OperatorGroup, PlayerId = character.Id });
            await db.SaveChangesAsync(ct);
        }

        await server.OnTheTickAsync(() => player.Groups.Add(PermGroup.OperatorGroup));
        await bot.ChatAsync($"/item {TestServer.DamageSword} 1", ct);
        var given = await NextAsync();
        IsAPair(given);
        var said = string.Join(", ", given.Bonuses.Where(b => b.BonusId != 0).Select(b => $"{(EApplyType)b.BonusId} {b.Value}"));
        await GmCommandChangeTests.SaysAsync(server, "item", $"x1 with {said}", ct);

        await server.GiveItemAsync(player, TestServer.DamageSword, s =>
        {
            Array.Clear(s.Attributes);
            s.Attributes[0] = new ItemAttribute((byte)EApplyType.NORMAL_HIT_DAMAGE_BONUS, -12);
            s.Attributes[1] = new ItemAttribute((byte)EApplyType.SKILL_DAMAGE_BONUS, -3);
        });
        var signed = await bot.WaitForAsync<SetItem>(i => i.ItemId == TestServer.DamageSword && i.Bonuses[0].Value == -12,
            HeadlessClient.DefaultTimeout, ct);
        signed.Bonuses[1].Value.Should().Be(-3);

        await bot.DisposeAsync();
        await server.WaitForTheSessionToEndAsync("media", ct);
        await server.Services.GetRequiredService<WriteBehindQueue>().FlushAsync();
        var (again, _) = await server.EnterGameAsync("media", "Media", ct);
        await using var _a = again;
        var back = await again.WaitForAsync<SetItem>(i => i.Position == signed.Position, HeadlessClient.DefaultTimeout, ct);
        (back.Bonuses[0].Value, back.Bonuses[1].Value).Should().Be(((short)-12, (short)-3));
    }

    /// <summary>With the bag full an NPC's sale of such a weapon is refused: no item reaches him and no yang leaves him</summary>
    [Fact]
    public async Task APurchaseWithNoRoom_GivesNoWeapon_AndTakesNoYangAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer();
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("cheio", "Cheio", ct);
        await using var _b = bot;
        var player = (PlayerEntity)server.Player("Cheio");
        var npc = server.SpawnMonster(TestServer.WildDog, player.PositionX + 100, player.PositionY);
        await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == npc.Vid, HeadlessClient.DefaultTimeout, ct);
        var full = false;
        for (var i = 0; i < 500 && !full; i++)
        {
            try { await server.GiveItemAsync(player, TestServer.Sword); }
            catch (InvalidOperationException) { full = true; }
        }

        full.Should().BeTrue();
        var shop = new Shop(server.Services.GetRequiredService<IItemManager>(),
            server.Services.GetRequiredService<ILogger<CreationBonusTests>>());
        shop.AddItem(TestServer.DamageSword, 1, 100);
        await server.OnTheTickAsync(() =>
        {
            player.AddPoint(EPoint.GOLD, 1_000);
            shop.Open(player, npc.Vid);
        });

        await bot.SendAsync(new ShopBuy { Position = 0, Count = 1 }, ct);
        await bot.WaitForAsync<ShopNoSpaceLeft>(null, HeadlessClient.DefaultTimeout, ct);
        await bot.SyncAsync(ct);

        bot.TryTake<SetItem>(i => i.ItemId == TestServer.DamageSword, out var _s).Should().BeFalse();
        await server.OnTheTickAsync(() => player.GetPoint(EPoint.GOLD).Should().Be(1_000));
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
