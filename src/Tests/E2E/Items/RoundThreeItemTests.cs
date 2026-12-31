using AwesomeAssertions;
using Pallasite.API;
using Pallasite.Game;
using Pallasite.Game.Extensions;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Game.Types.Players;
using Pallasite.API.Game.Types.Skills;
using Pallasite.API.Packets;
using Pallasite.API.Packets.Quest;
using Pallasite.Game.Skills;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>The scrolls of the stones, the stone bag and the consumables told by their numbers (docs/design/items/items-use.md)</summary>
public sealed class RoundThreeItemTests
{
    private const int BROKEN = 28960;

    private static ItemUseToItem Drag(ItemInstance source, ItemInstance target) => new()
    {
        SourceWindow = source.Window, SourcePosition = (ushort)source.Position, TargetWindow = target.Window, TargetPosition = (ushort)target.Position
    };

    private static int Count(PlayerEntity player, uint item) => player.Inventory.Items.Where(i => i.ItemId == item).Sum(i => i.Count);

    [Fact]
    public async Task TheScrolls_GiveTheStonesBack_AndTheBagGivesOneAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer();
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("pedras", "Pedras", ct);
        await using var _b = bot;
        var player = (PlayerEntity)server.Player("Pedras");
        var stone = (int)TestServer.PenetrationStone;
        var sword = await server.GiveItemAsync(player, TestServer.Sword, i =>
        {
            i.Sockets = [stone, stone, BROKEN];
            i.Bound = true;
        });
        var correction = await server.GiveItemAsync(player, TestServer.ShopCorrection);
        var extraction = await server.GiveItemAsync(player, TestServer.ExtractionScroll);

        await bot.SendAsync(Drag(correction, sword), ct);

        await server.WaitOnTheTickAsync(() => Count(player, TestServer.ShopCorrection) == 0, "corrected", ct);
        await server.OnTheTickAsync(() =>
        {
            sword.Sockets.Should().Equal([stone, 1, BROKEN], "the last whole stone, and no mark");
            Count(player, TestServer.PenetrationStone).Should().Be(1);
        });

        await bot.SendAsync(Drag(extraction, sword), ct);

        await server.WaitOnTheTickAsync(() => Count(player, TestServer.ExtractionScroll) == 0, "extracted", ct);
        await server.OnTheTickAsync(() =>
        {
            sword.Sockets.Should().Equal([BROKEN, 1, BROKEN]);
            Count(player, TestServer.PenetrationStone).Should().Be(2);
            player.Inventory.Items.Where(i => i.ItemId == TestServer.PenetrationStone).Should().OnlyContain(i => i.Bound, "they came out of a bound piece");
        });

        var bag = await server.GiveItemAsync(player, TestServer.StoneBag);
        await bot.SendAsync(new ItemUse { Window = bag.Window, Position = (ushort)bag.Position }, ct);

        await server.WaitOnTheTickAsync(() => Count(player, TestServer.StoneBag) == 0, "opened", ct);
        await server.OnTheTickAsync(() => Count(player, TestServer.PenetrationStone).Should().Be(3, "the only +0 stone of the test table"));
    }

    [Theory]
    [InlineData(false)] // not a free cell, nowhere to stack
    [InlineData(true)] // room only on a stack of one kind of stone: the draw must not decide
    public async Task TheStoneBag_AsksForAFreeCellBeforeItDrawsAsync(bool stack)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer();
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("cheio", "Cheio", ct);
        await using var _b = bot;
        var player = (PlayerEntity)server.Player("Cheio");
        var bag = await server.GiveItemAsync(player, TestServer.StoneBag);
        if (stack) await server.GiveItemAsync(player, TestServer.PenetrationStone);
        var room = true;
        while (room)
        {
            await server.GiveItemAsync(player, TestServer.KeptTrinket);
            await server.OnTheTickAsync(() => room = player.Bag.HasFreeSlotFor(bag));
        }

        await bot.SendAsync(new ItemUse { Window = bag.Window, Position = (ushort)bag.Position }, ct);
        await bot.WaitForAsync<ChatOutcoming>(m => m.Message == Texts.Boxes.NoSpace.Format(Language.Pt), HeadlessClient.DefaultTimeout, ct);
        await server.OnTheTickAsync(() =>
        {
            Count(player, TestServer.StoneBag).Should().Be(1);
            Count(player, TestServer.PenetrationStone).Should().Be(stack ? 1 : 0);
        });
    }

    [Fact]
    public async Task TheFirecrackerAndTheGoodies_EndWithDeath_TheFishDoesNotAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer();
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("festa", "Festa", ct);
        await using var _b = bot;
        var player = (PlayerEntity)server.Player("Festa");

        async Task<ItemInstance> UseAsync(uint item)
        {
            var given = await server.GiveItemAsync(player, item);
            await bot.SendAsync(new ItemUse { Window = given.Window, Position = (ushort)given.Position }, ct);
            await bot.SyncAsync(ct);
            return given;
        }

        foreach (var item in new[] { TestServer.BigFirecracker, TestServer.Goodies, TestServer.WarmWine, TestServer.HidingFish })
        {
            await UseAsync(item);
            await server.WaitOnTheTickAsync(() => Count(player, item) == 0, $"used {item}", ct);
        }

        await UseAsync(TestServer.WarmWine); // refused while it runs

        await server.OnTheTickAsync(() =>
        {
            Count(player, TestServer.WarmWine).Should().Be(1, "kept");
            player.GetAffectBonus(EApplyType.STUN_PCT).Should().Be(30);
            player.GetAffectBonus(EApplyType.MALL_ATTACK_BONUS).Should().Be(10, "the goodies and the wine side by side");
            player.GetAffectBonus(EApplyType.MOV_SPEED).Should().Be(20);
            player.UnseenByMonsters.Should().BeTrue();
            player.Die();
            player.GetAffectBonus(EApplyType.STUN_PCT).Should().Be(0);
            player.GetAffectBonus(EApplyType.MOV_SPEED).Should().Be(0);
            player.UnseenByMonsters.Should().BeTrue("death does not end the fish");
            player.AffectsToSave().Should().Contain(r => r.Type == 299, "and it is saved");
        });
    }

    private static string Row(int id, string name, int max) =>
        $"{id}\t{name}\t0\t1\t{max}\t0\tNONE\t0\t0\t0\t0\t0\t0\t0\t\t\tNONE\t0\t0\t\t0\t0\tNORMAL\t1\t1\t0\t0";

    [Fact]
    public async Task TheCompassTheFruitAndTheBooks_DoTheirWork_AndAKeptItemStaysAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer { Copies = [8002], SkillRows = [Row(129, "Polymorph", 40), Row(131, "Horse Summon", 10)] };
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("agulha", "Agulha", ct);
        await using var _b = bot;
        var player = (PlayerEntity)server.Player("Agulha");
        await server.OnTheTickAsync(() =>
        {
            player.Player.Level = 20;
            player.Player.Experience = 100_000;
            player.Skills.SetSkillGroup(ESkillGroup.BRANCH_A);
            server.SpawnMonster(8002, player.PositionX + 500, player.PositionY);
        });

        async Task UseAsync(ItemInstance item)
        {
            await bot.SendAsync(new ItemUse { Window = item.Window, Position = (ushort)item.Position }, ct);
            await bot.SyncAsync(ct);
        }

        var compass = await server.GiveItemAsync(player, TestServer.StoneCompass);
        await UseAsync(compass);
        await bot.WaitForAsync<TargetCreate>(null, HeadlessClient.DefaultTimeout, ct);
        for (var i = 0; i < 5; i++) await UseAsync(compass);
        await server.WaitOnTheTickAsync(() => Count(player, TestServer.StoneCompass) == 0, "six uses", ct);

        var fruit = await server.GiveItemAsync(player, TestServer.FruitOfLife);
        await UseAsync(fruit);
        await server.WaitOnTheTickAsync(() => Count(player, TestServer.FruitOfLife) == 0, "eaten", ct);
        var second = await server.GiveItemAsync(player, TestServer.ShopFruit); // one wait for both numbers
        await UseAsync(second);
        await server.OnTheTickAsync(() =>
        {
            player.Player.Alignment.Should().Be(20_000, "2,000 points as shown");
            Count(player, TestServer.ShopFruit).Should().Be(1, "not yet again");
            player.AffectsToSave().Should().Contain(r => r.Type == 0xFF03, "the wait is saved with the character");
        });

        foreach (var (book, skill) in new[] { (TestServer.HorseCallBook, ESkill.HORSE_SUMMON), (TestServer.PolymorphBook, ESkill.POLYMORPH) })
        {
            await server.OnTheTickAsync(() => player.AddAffect(PlayerSkills.BookReadBonusAffect, EApplyType.NONE, 0, 0, 3600, 0, evenIfZero: true));
            await UseAsync(await server.GiveItemAsync(player, book));
            await server.WaitOnTheTickAsync(() => Count(player, book) == 0, $"read {skill}", ct);
            await server.OnTheTickAsync(() =>
            {
                ((int)player.Skills[skill]!.Level).Should().Be(1);
                if (skill != ESkill.HORSE_SUMMON) return;
                var wait = ((Pallasite.API.Game.Skills.Skill)player.Skills[skill]!).NextReadTime - DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                wait.Should().BeInRange(24 * 3600 - 60, 24 * 3600, "one manual a day");
            });
        }

        var rocket = await server.GiveItemAsync(player, TestServer.ColourlessRocket);
        await UseAsync(rocket);
        await server.WaitOnTheTickAsync(() => Count(player, TestServer.ColourlessRocket) == 0, "flew", ct);

        var kept = await server.GiveItemAsync(player, TestServer.KeptTrinket);
        await UseAsync(kept);
        await server.OnTheTickAsync(() => Count(player, TestServer.KeptTrinket).Should().Be(1));

        // a row with no values: the book is kept, not read at the ordinary chance
        await UseAsync(await server.GiveItemAsync(player, TestServer.EmptyPolymorphBook));
        await server.OnTheTickAsync(() => Count(player, TestServer.EmptyPolymorphBook).Should().Be(1));

        // the arrow goes when he leaves, well before its minute
        await UseAsync(await server.GiveItemAsync(player, TestServer.StoneCompass));
        while (bot.TryTake<TargetDelete>(null, out _))
        {
        }

        await server.OnTheTickAsync(() => player.Teleport(player.PositionX + 200, player.PositionY));
        await bot.WaitForAsync<TargetDelete>(null, HeadlessClient.DefaultTimeout, ct);
    }
}
