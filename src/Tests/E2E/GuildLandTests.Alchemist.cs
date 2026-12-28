using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.World;
using Pallasite.API.Packets;
using Pallasite.API.Packets.Quest;
using Pallasite.Game;
using Pallasite.Game.Lands;
using Pallasite.Game.Mining;
using Pallasite.Game.Persistence;
using Pallasite.Game.Persistence.Entities.Guilds;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

// CG-14, the last step: the guild's alchemist. The smelting is the town's, at the guild's fee, and the owner can change his ore
public sealed partial class GuildLandTests
{
    private const uint CopperFurnace = 14301, SilverFurnace = 14302, SmeltPrice = 10_000, ChangeYang = 3_000_000;

    // invented numbers: each of the two smelters of the file is the alchemist of one ore
    private static string SmeltFile => $$"""
        { "spiritStones": [ {{TestServer.SpiritStone}} ],
          "ores": [ { "ore": {{TestServer.RawOre}}, "refined": {{TestServer.RefinedOre}}, "price": {{SmeltPrice}}, "smelter": {{TestServer.Smith}} },
                    { "ore": {{TestServer.RawOre2}}, "refined": {{TestServer.RefinedOre2}}, "price": {{SmeltPrice}}, "smelter": {{TestServer.OtherSmith}} } ] }
        """;

    private static string Furnace(uint number, uint npc) => $$"""
        { "number": {{number}}, "kind": "alchemist", "group": "furnace", "npc": {{npc}}, "players": true, "yang": 0,
          "ground": { "left": 200, "back": 200, "right": 200, "front": 200 } }
        """;

    private static string Furnaces => $$"""{ "buildings": [ {{Furnace(CopperFurnace, TestServer.Smith)}}, {{Furnace(SilverFurnace, TestServer.OtherSmith)}} ] }""";

    private sealed record Forge(TestServer Server, Visitor Owner, Visitor Stranger, uint Guild, uint Row) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            await Owner.DisposeAsync();
            await Stranger.DisposeAsync();
            await Server.DisposeAsync();
        }
    }

    /// <summary>A guild on plot 1 with a copper alchemist on it, its owner and a stranger beside him</summary>
    private static async Task<Forge> ForgeAsync(CancellationToken ct, IInterceptor? database = null)
    {
#pragma warning disable CA2000 // the Forge disposes of the three
        var server = await StartAsync(Lands, buildings: Furnaces, mining: SmeltFile, database: database);
        server.Services.GetRequiredService<MiningService>().Roller = (min, _) => min; // every draw succeeds
        var owner = await OwnerAsync(server, "Forno", ct);
        var stranger = await ArriveAsync(server, "Fundidor", ct);
#pragma warning restore CA2000
        uint row;
        using (var scope = server.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
            var building = new GuildBuilding { PlotId = 1, Number = CopperFurnace, X = 61_000, Y = 61_000 };
            db.GuildBuildings.Add(building);
            await db.SaveChangesAsync(ct);
            row = building.Id;
        }

        await server.OnTheTickAsync(() => server.Services.GetRequiredService<LandService>().RefreshAsync());
        return new Forge(server, owner, stranger, owner.Player.Player.GuildId!.Value, row);
    }

    private static async Task<IEntity> AlchemistOfAsync(TestServer server, Visitor who, uint npc, CancellationToken ct)
    {
        IEntity? found = null;
        await server.WaitOnTheTickAsync(() => (found = who.Player.NearbyEntities.FirstOrDefault(e => e is MonsterEntity && e.EntityClass == npc)) is not null,
            "the alchemist is in sight", ct);
        return found!;
    }

    private static Task<QuestScript> PageAsync(Visitor who, string part, CancellationToken ct) =>
        who.Bot.WaitForAsync<QuestScript>(s => s.Source.Contains(part, StringComparison.Ordinal), HeadlessClient.DefaultTimeout, ct);

    private static Task ChooseAsync(Visitor who, byte answer, CancellationToken ct) => who.Bot.SendAsync(new QuestAnswer { Answer = answer }, ct);

    private static Task DragAsync(Visitor who, IEntity to, ItemInstance item, CancellationToken ct) =>
        who.Bot.SendAsync(new ItemGive { TargetVid = to.Vid, Window = item.Window, Position = (ushort)item.Position, Count = 1 }, ct);

    /// <summary>100 ore (or <paramref name="count"/>) and a stone, the stone never in the first place of the bag</summary>
    private static async Task<(ItemInstance Ore, ItemInstance Stone)> OreAndStoneAsync(TestServer server, Visitor who, byte count = 100) =>
        (await server.GiveItemAsync(who.Player, TestServer.RawOre, x => x.Count = count), await server.GiveItemAsync(who.Player, TestServer.SpiritStone));

    private static async Task<bool> HasAsync(TestServer server, Visitor who, uint item)
    {
        var has = false;
        await server.OnTheTickAsync(() => has = who.Player.Inventory.Items.Any(x => x.ItemId == item));
        return has;
    }

    /// <summary>Drag, yes, pick: up to the answer of the stone</summary>
    private static async Task ToTheStoneAsync(Visitor who, IEntity alchemist, ItemInstance ore, CancellationToken ct)
    {
        await DragAsync(who, alchemist, ore, ct);
        await PageAsync(who, "[QUESTION", ct);
        await ChooseAsync(who, 0, ct);
        await PageAsync(who, "[SELECT_ITEM]", ct);
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public async Task AtTheGuildsAlchemist_TheDragSmeltsNothing_YesAndTheStoneDo_AndTheGuildGetsATenthOfAStrangersFeeAsync(bool member, bool works)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var forge = await ForgeAsync(ct);
        var (server, who) = (forge.Server, member ? forge.Owner : forge.Stranger);
        if (!works) server.Services.GetRequiredService<MiningService>().Roller = (_, max) => max - 1;
        var fee = member ? SmeltPrice * 90 / 100 : SmeltPrice;
        var alchemist = await AlchemistOfAsync(server, who, TestServer.Smith, ct);
        var (ore, stone) = await OreAndStoneAsync(server, who);

        await DragAsync(who, alchemist, ore, ct);
        var offer = await PageAsync(who, "[QUESTION", ct);
        offer.Source.Should().Contain(Pt(Texts.Lands.AlchemistTerms, 60, fee));
        (await HasAsync(server, who, TestServer.RawOre)).Should().BeTrue("nothing is smelted at the drag");
        await ChooseAsync(who, 0, ct);
        await PageAsync(who, "[SELECT_ITEM]", ct);
        await who.Bot.SendAsync(new ScriptSelectItem { Selection = stone.Position }, ct);

        await PageAsync(who, works ? Pt(Texts.Lands.AlchemistSucceeded, "") [..10] : Pt(Texts.Lands.AlchemistFailed), ct);
        (await HasAsync(server, who, TestServer.RawOre)).Should().BeFalse();
        (await HasAsync(server, who, TestServer.SpiritStone)).Should().BeFalse();
        (await HasAsync(server, who, TestServer.RefinedOre)).Should().Be(works);
        who.Player.GetPoint(EPoint.GOLD).Should().Be(Yang - fee);
        (await GuildGoldAsync(server, forge.Guild)).Should().Be(member ? 0 : SmeltPrice / 10);
    }

    [Theory]
    [InlineData("few")]
    [InlineData("no")]
    [InlineData("first place")]
    [InlineData("not a stone")]
    [InlineData("alchemist gone")]
    public async Task ASmeltingThatIsNotMade_TakesNothingAsync(string why)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var forge = await ForgeAsync(ct);
        var (server, who) = (forge.Server, forge.Stranger);
        var alchemist = await AlchemistOfAsync(server, who, TestServer.Smith, ct);
        var (ore, stone) = await OreAndStoneAsync(server, who, why == "few" ? (byte)99 : (byte)100);

        if (why == "few")
        {
            await DragAsync(who, alchemist, ore, ct);
            await PageAsync(who, Pt(Texts.Digging.SmeltFew, 100), ct);
        }
        else if (why == "no")
        {
            await DragAsync(who, alchemist, ore, ct);
            await PageAsync(who, "[QUESTION", ct);
            await ChooseAsync(who, 1, ct);
        }
        else
        {
            await ToTheStoneAsync(who, alchemist, ore, ct);
            if (why == "alchemist gone")
            {
                using (var scope = server.Services.CreateScope())
                {
                    await scope.ServiceProvider.GetRequiredService<GameDbContext>().GuildBuildings.Where(x => x.Id == forge.Row).ExecuteDeleteAsync(ct);
                }

                await server.OnTheTickAsync(() => server.Services.GetRequiredService<LandService>().RefreshAsync());
            }

            var place = why switch { "first place" => 0u, "not a stone" => ore.Position, _ => stone.Position };
            await who.Bot.SendAsync(new ScriptSelectItem { Selection = place }, ct);
            if (why == "alchemist gone") await HearsAsync(who, Pt(Texts.Lands.AlchemistGone), ct);
            else await PageAsync(who, Pt(Texts.Lands.AlchemistNoStonePicked), ct);
        }

        await who.Bot.SyncAsync(ct);
        (await HasAsync(server, who, TestServer.RawOre)).Should().BeTrue();
        (await HasAsync(server, who, TestServer.SpiritStone)).Should().BeTrue();
        who.Player.GetPoint(EPoint.GOLD).Should().Be(Yang);
        (await GuildGoldAsync(server, forge.Guild)).Should().Be(0);
    }

    /// <summary>The owner with yang for it, at the question "which ore"</summary>
    private static async Task<IEntity> AskOreAsync(Forge forge, CancellationToken ct)
    {
        await forge.Server.OnTheTickAsync(() => forge.Owner.Player.SetPoint(EPoint.GOLD, ChangeYang + 5));
        var alchemist = await AlchemistOfAsync(forge.Server, forge.Owner, TestServer.Smith, ct);
        await forge.Owner.Bot.SendAsync(new ClickNpc { Vid = alchemist.Vid }, ct);
        await PageAsync(forge.Owner, "[QUESTION", ct);
        return alchemist;
    }

    private static async Task<uint> FurnaceNumberAsync(Forge forge)
    {
        using var scope = forge.Server.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<GameDbContext>().GuildBuildings.AsNoTracking().Where(x => x.Id == forge.Row)
            .Select(x => x.Number).SingleAsync();
    }

    [Fact]
    public async Task TheOwnerChangesTheOre_AfterASecondYes_ForItsPrice_AndNobodyElseIsAnsweredAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var forge = await ForgeAsync(ct);
        var (server, owner) = (forge.Server, forge.Owner);
        var alchemist = await AlchemistOfAsync(server, forge.Stranger, TestServer.Smith, ct);
        await forge.Stranger.Bot.SendAsync(new ClickNpc { Vid = alchemist.Vid }, ct);
        await forge.Stranger.Bot.SyncAsync(ct);
        forge.Stranger.Bot.TryTake<QuestScript>(null, out _).Should().BeFalse();

        await AskOreAsync(forge, ct);
        await ChooseAsync(owner, 0, ct); // the one he has
        await PageAsync(owner, Pt(Texts.Lands.OreAlready), ct);
        owner.Player.GetPoint(EPoint.GOLD).Should().Be(ChangeYang + 5);
        await ChooseAsync(owner, 254, ct);

        await AskOreAsync(forge, ct);
        await ChooseAsync(owner, 1, ct);
        await PageAsync(owner, "[QUESTION", ct);
        (await FurnaceNumberAsync(forge)).Should().Be(CopperFurnace, "not before the second yes");
        await ChooseAsync(owner, 0, ct);

        await HearsAsync(owner, Pt(Texts.Lands.OreChanged), ct);
        owner.Player.GetPoint(EPoint.GOLD).Should().Be(5);
        (await FurnaceNumberAsync(forge)).Should().Be(SilverFurnace);
        var silver = await AlchemistOfAsync(server, owner, TestServer.OtherSmith, ct);
        (silver.PositionX, silver.PositionY).Should().Be((alchemist.PositionX, alchemist.PositionY));
        await server.WaitOnTheTickAsync(() => owner.Player.NearbyEntities.All(e => e.Vid != alchemist.Vid), "the copper one is gone", ct);
        await TestServer.WaitUntilAsync(async () => (await SavedAsync(server, owner.Player.Player.Id)).Gold == 5, "the price is saved", ct);
    }

    [Fact]
    public async Task AnOreChangedInTheDatabaseMeanwhile_IsNotChangedAgain_AndNothingIsChargedAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var forge = await ForgeAsync(ct);
        var (server, owner) = (forge.Server, forge.Owner);
        await AskOreAsync(forge, ct);
        await ChooseAsync(owner, 1, ct);
        await PageAsync(owner, "[QUESTION", ct);
        using (var scope = server.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<GameDbContext>().GuildBuildings.Where(x => x.Id == forge.Row)
                .ExecuteUpdateAsync(x => x.SetProperty(b => b.Number, SilverFurnace), ct); // the world has not read it
        }

        await ChooseAsync(owner, 0, ct);

        await HearsAsync(owner, Pt(Texts.Lands.OreNotChanged), ct);
        owner.Player.GetPoint(EPoint.GOLD).Should().Be(ChangeYang + 5);
    }

    private static async Task NothingTakenAsync(Forge forge, Visitor who, CancellationToken ct)
    {
        await who.Bot.SyncAsync(ct);
        (await HasAsync(forge.Server, who, TestServer.RawOre)).Should().BeTrue();
        (await HasAsync(forge.Server, who, TestServer.SpiritStone)).Should().BeTrue();
        who.Player.GetPoint(EPoint.GOLD).Should().Be(Yang);
        (await GuildGoldAsync(forge.Server, forge.Guild)).Should().Be(0);
    }

    [Theory]
    [InlineData((byte)1)]
    [InlineData((byte)100)]
    public async Task WhatIsNoOre_OpensNoDialogueOfTheAlchemist_AndTheNextOreDoesAsync(byte count)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var forge = await ForgeAsync(ct);
        var (server, who) = (forge.Server, forge.Stranger);
        var alchemist = await AlchemistOfAsync(server, who, TestServer.Smith, ct);
        var (ore, stone) = await OreAndStoneAsync(server, who);
        await server.OnTheTickAsync(() => stone.Count = count);

        await DragAsync(who, alchemist, stone, ct);
        await who.Bot.SyncAsync(ct);

        who.Bot.TryTake<QuestScript>(null, out _).Should().BeFalse();
        await server.OnTheTickAsync(() => who.Player.CurrentQuest.Should().BeNull());
        await DragAsync(who, alchemist, ore, ct);
        await PageAsync(who, "[QUESTION", ct);
    }

    [Theory]
    [InlineData("joins")]
    [InlineData("leaves")]
    [InlineData("chance")]
    public async Task TermsThatChangedWhileTheDialogueWasOpen_TakeNothingAsync(string what)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var forge = await ForgeAsync(ct);
        var (server, who) = (forge.Server, forge.Stranger);
        if (what == "leaves") await SetMemberAsync(server, who, forge.Guild, true, ct);
        var alchemist = await AlchemistOfAsync(server, who, TestServer.Smith, ct);
        var (ore, stone) = await OreAndStoneAsync(server, who);
        await ToTheStoneAsync(who, alchemist, ore, ct);

        if (what == "chance")
        {
            MiningFile.TryParse(SmeltFile.Replace("{ \"spiritStones\"", "{ \"ownChance\": 50, \"spiritStones\"", StringComparison.Ordinal), out var file, out var error)
                .Should().BeTrue(error);
            await server.OnTheTickAsync(() => server.Services.GetRequiredService<MiningService>().Set(file));
        }
        else
        {
            await SetMemberAsync(server, who, forge.Guild, what == "joins", ct);
        }

        await who.Bot.SendAsync(new ScriptSelectItem { Selection = stone.Position }, ct);

        await HearsAsync(who, Pt(Texts.Lands.AlchemistAgain), ct);
        await NothingTakenAsync(forge, who, ct);
    }

    [Fact]
    public async Task OreThatIsNoLongerAHundredAtThePick_TakesNothingAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var forge = await ForgeAsync(ct);
        var (server, who) = (forge.Server, forge.Stranger);
        var alchemist = await AlchemistOfAsync(server, who, TestServer.Smith, ct);
        var (ore, stone) = await OreAndStoneAsync(server, who);
        await ToTheStoneAsync(who, alchemist, ore, ct);
        await server.OnTheTickAsync(() => ore.Count = 40); // split, sold in part...

        await who.Bot.SendAsync(new ScriptSelectItem { Selection = stone.Position }, ct);

        await HearsAsync(who, Pt(Texts.Digging.SmeltFew, 100), ct);
        await NothingTakenAsync(forge, who, ct);
    }

    [Fact]
    public async Task OreMovedToAnotherPlaceBeforeThePick_TakesNothing_AndHeIsToldAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var forge = await ForgeAsync(ct);
        var (server, who) = (forge.Server, forge.Stranger);
        var alchemist = await AlchemistOfAsync(server, who, TestServer.Smith, ct);
        var (ore, stone) = await OreAndStoneAsync(server, who);
        await ToTheStoneAsync(who, alchemist, ore, ct);
        var from = (ushort)ore.Position;
        await who.Bot.SendAsync(new ItemMove { FromWindow = ore.Window, FromPosition = from, ToWindow = ore.Window, ToPosition = 30, Count = 100 }, ct);
        await server.WaitOnTheTickAsync(() => ore.Position == 30, "the ore is moved", ct);

        await who.Bot.SendAsync(new ScriptSelectItem { Selection = stone.Position }, ct);

        await HearsAsync(who, Pt(Texts.Lands.AlchemistOreMoved), ct);
        await NothingTakenAsync(forge, who, ct);
    }

    [Fact]
    public async Task AnAnswerToAChoiceAtTheItemPick_EndsTheDialogue_AndTakesNothingAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var forge = await ForgeAsync(ct);
        var (server, who) = (forge.Server, forge.Stranger);
        var alchemist = await AlchemistOfAsync(server, who, TestServer.Smith, ct);
        var (ore, stone) = await OreAndStoneAsync(server, who);
        await ToTheStoneAsync(who, alchemist, ore, ct);

        await ChooseAsync(who, 0, ct);
        await who.Bot.SyncAsync(ct);

        await server.OnTheTickAsync(() => who.Player.CurrentQuest.Should().BeNull());
        await who.Bot.SendAsync(new ScriptSelectItem { Selection = stone.Position }, ct); // too late
        await NothingTakenAsync(forge, who, ct);
    }

    [Fact]
    public async Task ASecondDrag_AndAPickNobodyAskedFor_ChangeNothing_AndOneSmeltingIsMadeAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var forge = await ForgeAsync(ct);
        var (server, who) = (forge.Server, forge.Stranger);
        var alchemist = await AlchemistOfAsync(server, who, TestServer.Smith, ct);
        var (ore, stone) = await OreAndStoneAsync(server, who);
        await who.Bot.SendAsync(new ScriptSelectItem { Selection = stone.Position }, ct); // no dialogue at all

        await DragAsync(who, alchemist, ore, ct);
        await DragAsync(who, alchemist, ore, ct);
        await PageAsync(who, "[QUESTION", ct);
        await who.Bot.SendAsync(new ScriptSelectItem { Selection = stone.Position }, ct); // at the yes or no
        await who.Bot.SyncAsync(ct);
        who.Bot.TryTake<QuestScript>(null, out _).Should().BeFalse("one dialogue, still at its question");
        await NothingTakenAsync(forge, who, ct);

        await ChooseAsync(who, 0, ct);
        await PageAsync(who, "[SELECT_ITEM]", ct);
        await who.Bot.SendAsync(new ScriptSelectItem { Selection = stone.Position }, ct);
        await who.Bot.SendAsync(new ScriptSelectItem { Selection = stone.Position }, ct);
        await PageAsync(who, Pt(Texts.Lands.AlchemistSucceeded, "")[..10], ct);
        await who.Bot.SyncAsync(ct);
        who.Player.GetPoint(EPoint.GOLD).Should().Be(Yang - SmeltPrice);
    }

    [Fact]
    public async Task AMemberWhoIsNotTheOwner_GetsNoAnswerToAClickAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var forge = await ForgeAsync(ct);
        var (server, member) = (forge.Server, forge.Stranger);
        await SetMemberAsync(server, member, forge.Guild, true, ct);
        var alchemist = await AlchemistOfAsync(server, member, TestServer.Smith, ct);

        await member.Bot.SendAsync(new ClickNpc { Vid = alchemist.Vid }, ct);
        await member.Bot.SyncAsync(ct);
        await member.Bot.SyncAsync(ct); // the owner is asked of the database first

        member.Bot.TryTake<QuestScript>(null, out _).Should().BeFalse();
    }

    [Theory]
    [InlineData(true)] // the building is pulled down
    [InlineData(false)] // the plot is lost
    public async Task AChangeConfirmedAfterTheFurnaceIsNoLongerHis_ChargesNothingAsync(bool pulledDown)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var forge = await ForgeAsync(ct);
        var (server, owner) = (forge.Server, forge.Owner);
        await AskOreAsync(forge, ct);
        await ChooseAsync(owner, 1, ct);
        await PageAsync(owner, "[QUESTION", ct);
        using (var scope = server.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<GameDbContext>(); // the world has not read it
            if (pulledDown) await db.GuildBuildings.Where(x => x.Id == forge.Row).ExecuteDeleteAsync(ct);
            else await db.GuildLands.ExecuteDeleteAsync(ct);
        }

        await ChooseAsync(owner, 0, ct);

        await HearsAsync(owner, Pt(Texts.Lands.OreNotChanged), ct);
        owner.Player.GetPoint(EPoint.GOLD).Should().Be(ChangeYang + 5);
    }

    [Fact]
    public async Task AChangeWhoseAnswerWasLost_AndConfirmedTwice_IsMadeAndPaidOnceAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var lost = new LostAnswer("UPDATE \"GuildBuildings\"");
        await using var forge = await ForgeAsync(ct, lost);
        var (server, owner) = (forge.Server, forge.Owner);
        await AskOreAsync(forge, ct);
        await ChooseAsync(owner, 1, ct);
        await PageAsync(owner, "[QUESTION", ct);
        lost.Arm = 1;

        await ChooseAsync(owner, 0, ct);
        await ChooseAsync(owner, 0, ct);

        await HearsAsync(owner, Pt(Texts.Lands.OreChanged), ct);
        lost.Arm.Should().Be(0, "the change was the one whose answer was lost");
        (await FurnaceNumberAsync(forge)).Should().Be(SilverFurnace);
        await TestServer.WaitUntilAsync(async () => (await SavedAsync(server, owner.Player.Player.Id)).Gold == 5, "paid once", ct);
        owner.Player.GetPoint(EPoint.GOLD).Should().Be(5);
    }
}
