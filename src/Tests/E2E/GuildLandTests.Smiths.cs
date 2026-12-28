using Text = Pallasite.API.Text;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.World;
using Pallasite.API.Packets.Quest;
using Pallasite.API.Packets.Refine;
using Pallasite.API.Game.Types;
using Pallasite.Game;
using Pallasite.API.Packets;
using Pallasite.Game.Extensions;
using Pallasite.Game.Lands;
using Pallasite.Game.Persistence;
using Pallasite.Game.Persistence.Entities.Guilds;
using Pallasite.Game.PlayerUtils;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

// CG-14, the sixth step: the guild's smiths. The upgrade is the town's, on the guild's terms
public sealed partial class GuildLandTests
{
    private const uint SmithNpc = 9108, TownFee = 10_000; // TestServer.RefineSword: 10000 yang, 60 %, two of RefineMaterial

    private static string SmithBuilding(string kind) => $$"""
        { "buildings": [ { "number": {{Smith}}, "kind": "{{kind}}", "npc": {{SmithNpc}}, "players": true, "yang": 0,
            "ground": { "left": 200, "back": 200, "right": 200, "front": 200 } } ] }
        """;

    /// <summary>The guild of <paramref name="owner"/> (plot 1) with a smith on it, at (61000, 61000) of the map</summary>
    private static async Task<uint> BuildSmithAsync(TestServer server, CancellationToken ct)
    {
        uint id;
        using (var scope = server.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
            var row = new GuildBuilding { PlotId = 1, Number = Smith, X = 61_000, Y = 61_000 };
            db.GuildBuildings.Add(row);
            await db.SaveChangesAsync(ct);
            id = row.Id;
        }

        await server.OnTheTickAsync(() => server.Services.GetRequiredService<LandService>().RefreshAsync());
        return id;
    }

    private static async Task<IEntity> SmithOfAsync(TestServer server, Visitor who, CancellationToken ct)
    {
        IEntity? found = null;
        await server.WaitOnTheTickAsync(() => (found = who.Player.NearbyEntities.FirstOrDefault(e =>
            e is MonsterEntity && e.EntityClass == SmithNpc)) is not null, "the smith is in sight", ct);
        return found!;
    }

    private static async Task<(ItemInstance Sword, ItemInstance Material)> GivePiecesAsync(TestServer server, Visitor who) =>
        (await server.GiveItemAsync(who.Player, TestServer.RefineSword),
            await server.GiveItemAsync(who.Player, TestServer.RefineMaterial, x => x.Count = 2));

    private static Task GiveToSmithAsync(Visitor who, IEntity smith, ItemInstance sword, CancellationToken ct) =>
        who.Bot.SendAsync(new ItemGive { TargetVid = smith.Vid, Window = sword.Window, Position = (ushort)sword.Position, Count = 1 }, ct);

    private static async Task<RefineInformation> OfferAsync(Visitor who, IEntity smith, ItemInstance sword, CancellationToken ct)
    {
        await GiveToSmithAsync(who, smith, sword, ct);
        return await who.Bot.WaitForAsync<RefineInformation>(null, HeadlessClient.DefaultTimeout, ct);
    }

    /// <summary>One refine that works; what it cost</summary>
    private static async Task<uint> RefineAsync(TestServer server, Visitor who, IEntity smith, CancellationToken ct)
    {
        var (sword, _) = await GivePiecesAsync(server, who);
        ((PlayerEntity)who.Player).RollInclusive = (min, _) => min;
        var before = who.Player.GetPoint(EPoint.GOLD);
        var offer = await OfferAsync(who, smith, sword, ct);
        offer.Probability.Should().Be(70, "ten points over the town's");
        await who.Bot.SendAsync(new RefineRequest { Position = offer.Position, Type = offer.Type }, ct);
        await HearsAsync(who, "RefineSuceeded", ct);
        var cost = before - who.Player.GetPoint(EPoint.GOLD);
        offer.Cost.Should().Be((int)cost, "what was told is what is charged");
        return cost;
    }

    private static async Task<uint> GuildGoldAsync(TestServer server, uint guild)
    {
        using var scope = server.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<GameDbContext>().Guilds.AsNoTracking().Where(x => x.Id == guild).Select(x => x.Gold)
            .SingleAsync();
    }

    [Fact]
    public async Task AtTheGuildsSmith_AMemberPays90_AStranger100_AndOneOfAnotherKingdom300_TheGuildGetsATenthOfAStrangersAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync(Lands, buildings: SmithBuilding("smith-weapon"));
        await using var owner = await OwnerAsync(server, "Forja", ct);
        await using var stranger = await ArriveAsync(server, "Estranho", ct);
        await BuildSmithAsync(server, ct);
        var smith = await SmithOfAsync(server, owner, ct);
        (smith.PositionX, smith.PositionY).Should().Be((409_600 + 61_000, 896_000 + 61_200), "at the middle of the building's front");
        var guild = owner.Player.Player.GuildId!.Value;

        (await RefineAsync(server, owner, smith, ct)).Should().Be(TownFee * 90 / 100);
        await HearsAsync(owner, Pt(Texts.Lands.SmithAsksMember, 70, 9_000u), ct);
        (await GuildGoldAsync(server, guild)).Should().Be(0, "a member's fee gives the guild nothing");

        (await RefineAsync(server, stranger, smith, ct)).Should().Be(TownFee);
        (await RefineAsync(server, stranger, smith, ct)).Should().Be(TownFee);
        (await GuildGoldAsync(server, guild)).Should().Be(2 * TownFee / 10, "two refines, two shares");

        var homes = server.Services.GetRequiredService<IOptions<GameOptions>>().Value.Pvp.HomeMaps;
        homes[TestServer.MapName] = stranger.Player.Empire == EEmpire.JINNO ? EEmpire.CHUNJO : EEmpire.JINNO;
        (await RefineAsync(server, stranger, smith, ct)).Should().Be(TownFee * 3);
        (await GuildGoldAsync(server, guild)).Should().Be(2 * TownFee / 10 + TownFee * 3 / 10, "out of the fee, never on top of it");
    }

    [Fact]
    public async Task AShareThatDoesNotFit_IsCut_AndTheUpgradeIsMadeAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync(Lands, buildings: SmithBuilding("smith-weapon"), options: o => o.Guild.MaxMoney = 1_500);
        await using var owner = await OwnerAsync(server, "Cheio", ct);
        await using var stranger = await ArriveAsync(server, "Cliente", ct);
        await BuildSmithAsync(server, ct);
        var smith = await SmithOfAsync(server, stranger, ct);
        var guild = owner.Player.Player.GuildId!.Value;

        for (var i = 0; i < 3; i++) (await RefineAsync(server, stranger, smith, ct)).Should().Be(TownFee);

        (await GuildGoldAsync(server, guild)).Should().Be(1_500, "1000, then 500 of the second, then nothing");
        using var scope = server.Services.CreateScope();
        (await scope.ServiceProvider.GetRequiredService<GameDbContext>().GuildMoneyMoves.AsNoTracking().Where(x => x.GuildId == guild)
            .Select(x => x.Amount).ToListAsync(ct)).Should().BeEquivalentTo([1_000L, 500L]);
        server.Logs.Should().Contain(x => x.Contains("500 lost to the most it keeps", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(false)] // the building is pulled down
    [InlineData(true)] // the plot is another guild's
    public async Task WhenTheSmithGoesWithAWindowOpen_NothingIsTaken_AndTheGuildGetsNothingAsync(bool plotLost)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync(Lands, buildings: SmithBuilding("smith-weapon"));
        await using var owner = await OwnerAsync(server, "Antigo", ct);
        await using var stranger = await ArriveAsync(server, "Tarde", ct, guild: plotLost ? "Novos" : null);
        var building = await BuildSmithAsync(server, ct);
        var smith = await SmithOfAsync(server, stranger, ct);
        var guild = owner.Player.Player.GuildId!.Value;
        var (sword, material) = await GivePiecesAsync(server, stranger);
        var offer = await OfferAsync(stranger, smith, sword, ct);

        using (var scope = server.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
            if (plotLost)
            {
                var other = stranger.Player.Player.GuildId!.Value;
                await db.GuildLands.ExecuteUpdateAsync(x => x.SetProperty(l => l.GuildId, other), ct);
            }
            else
            {
                await db.GuildBuildings.Where(x => x.Id == building).ExecuteDeleteAsync(ct);
            }
        }

        await server.OnTheTickAsync(() => server.Services.GetRequiredService<LandService>().RefreshAsync());
        await stranger.Bot.SendAsync(new RefineRequest { Position = offer.Position, Type = offer.Type }, ct);
        await HearsAsync(stranger, Pt(Texts.Lands.SmithGone), ct);

        (stranger.Player.GetPoint(EPoint.GOLD), material.Count, sword.ItemId).Should().Be((Yang, (byte)2, TestServer.RefineSword));
        (await GuildGoldAsync(server, guild)).Should().Be(0);
        if (!plotLost) return;
        // the building stays with the plot: its smith is the new owner's now
        var mine = await SmithOfAsync(server, stranger, ct);
        mine.Vid.Should().NotBe(smith.Vid);
        (await RefineAsync(server, stranger, mine, ct)).Should().Be(TownFee * 90 / 100);
    }

    [Fact]
    public async Task ASmithOfAnotherKind_DoesNotTakeThePieceAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync(Lands, buildings: SmithBuilding("smith-armor"));
        await using var owner = await OwnerAsync(server, "Couracas", ct);
        await BuildSmithAsync(server, ct);
        var smith = await SmithOfAsync(server, owner, ct);
        var (sword, _) = await GivePiecesAsync(server, owner);

        await GiveToSmithAsync(owner, smith, sword, ct);

        await HearsAsync(owner, Pt(Texts.Lands.SmithNotHisKind), ct);
    }
}
