using Text = Pallasite.API.Text;
using System.Data.Common;
using AwesomeAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore.Diagnostics;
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
using GuildMember = Pallasite.Game.Persistence.Entities.Guilds.GuildMember;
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

    // walls as wide as the ground (flush with the front), and a ring round the front with free ground inside it that nobody can walk to
    private const uint Walled = 14201, Ring = 14202;

    private static string WalledSmiths => $$"""
        { "buildings": [
          { "number": {{Smith}}, "kind": "smith-weapon", "npc": {{SmithNpc}}, "players": true, "yang": 0,
            "ground": { "left": 200, "back": 200, "right": 200, "front": 200 } },
          { "number": {{Walled}}, "kind": "smith-weapon", "npc": {{SmithNpc}}, "players": true, "yang": 0,
            "ground": { "left": 200, "back": 200, "right": 200, "front": 200 },
            "walls": [ { "left": 200, "back": 200, "right": 200, "front": 200 } ] },
          { "number": {{Ring}}, "players": true, "yang": 0, "ground": { "left": 300, "back": 300, "right": 300, "front": 300 },
            "walls": [ { "left": 300, "back": 300, "right": -150, "front": 300 }, { "left": -150, "back": 300, "right": 300, "front": 300 },
              { "left": 300, "back": 300, "right": 300, "front": -150 }, { "left": 300, "back": -150, "right": 300, "front": 300 } ] }
        ] }
        """;

    private static async Task AddBuildingAsync(TestServer server, uint number, int x, int y, CancellationToken ct)
    {
        using (var scope = server.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
            db.GuildBuildings.Add(new GuildBuilding { PlotId = 1, Number = number, X = x, Y = y });
            await db.SaveChangesAsync(ct);
        }

        await server.OnTheTickAsync(() => server.Services.GetRequiredService<LandService>().RefreshAsync());
    }

    private static async Task<(int X, int Y)> SmithMovesAsync(TestServer server, Visitor who, (int X, int Y) from, CancellationToken ct)
    {
        IEntity? found = null;
        await server.WaitOnTheTickAsync(() =>
        {
            var smiths = who.Player.NearbyEntities.Where(e => e is MonsterEntity && e.EntityClass == SmithNpc).ToList();
            found = smiths is [var one] && (one.PositionX, one.PositionY) != from ? one : null;
            return found is not null;
        }, "one smith, somewhere else", ct);
        return (found!.PositionX, found.PositionY);
    }

    [Fact]
    public async Task ASmithWhoseFrontIsWalled_StandsOnTheNearestOpenGroundAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync(Lands, buildings: WalledSmiths);
        await using var owner = await OwnerAsync(server, "Murado", ct);
        await using var visitor = await ArriveAsync(server, "Fora", ct);

        // the front at 61210: inside a square of 50 that the wall touches
        await AddBuildingAsync(server, Walled, 61_000, 61_010, ct);

        var smith = await SmithOfAsync(server, visitor, ct);
        (smith.PositionX, smith.PositionY).Should().NotBe(Spot(61_000, 61_210));
        Math.Abs(smith.PositionX - Spot(61_000, 0).X).Should().BeLessThanOrEqualTo(100);
        smith.PositionY.Should().BeInRange(Spot(0, 61_200).Y, Spot(0, 61_300).Y, "just out of the wall, on the front side");
        (await WalksAsync(server, visitor, Spot(61_000, 61_800), (smith.PositionX, smith.PositionY))).Should().BeTrue();
        (await RefineAsync(server, visitor, smith, ct)).Should().Be(TownFee);
    }

    [Fact]
    public async Task ASmithShutInByANewBuilding_MovesOutToWhereHeCanBeReachedAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync(Lands, buildings: WalledSmiths);
        await using var owner = await OwnerAsync(server, "Cercado", ct);
        await AddBuildingAsync(server, Smith, 61_000, 60_800, ct);
        var smith = await SmithOfAsync(server, owner, ct);
        (smith.PositionX, smith.PositionY).Should().Be(Spot(61_000, 61_000));

        await AddBuildingAsync(server, Ring, 61_000, 61_000, ct); // round his spot, which stays free ground

        var (x, y) = await SmithMovesAsync(server, owner, Spot(61_000, 61_000), ct);
        Math.Max(Math.Abs(x - Spot(61_000, 0).X), Math.Abs(y - Spot(0, 61_000).Y)).Should().BeGreaterThan(300, "out of the ring");
    }

    [Fact]
    public async Task ThePlotIsWalkedOnlyWhenSomethingOnItChangedAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync(Lands, buildings: WalledSmiths);
        await using var owner = await OwnerAsync(server, "Contado", ct);
        var lands = server.Services.GetRequiredService<LandService>();
        await AddBuildingAsync(server, Smith, 60_400, 60_400, ct);
        await AddBuildingAsync(server, Walled, 61_600, 60_400, ct);
        var walks = lands.SmithWalks;
        walks.Should().Be(2, "one for each building placed, whatever the smiths on the plot");

        for (var i = 0; i < 3; i++) await server.OnTheTickAsync(() => lands.RefreshAsync()); // a member joined, a share came in

        lands.SmithWalks.Should().Be(walks);
        await AddBuildingAsync(server, Ring, 61_000, 61_600, ct);
        lands.SmithWalks.Should().Be(walks + 1);
    }

    private static async Task SetMemberAsync(TestServer server, Visitor who, uint guild, bool member, CancellationToken ct)
    {
        using (var scope = server.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
            var player = who.Player.Player.Id;
            if (member)
            {
                db.GuildMembers.Add(new GuildMember { GuildId = guild, PlayerId = player, RankPosition = 15 });
                await db.SaveChangesAsync(ct);
            }
            else
            {
                await db.GuildMembers.Where(x => x.PlayerId == player).ExecuteDeleteAsync(ct);
            }
        }

        await server.OnTheTickAsync(() => who.Player.RefreshGuildAsync());
    }

    [Theory]
    [InlineData(true)] // a stranger joins the guild
    [InlineData(false)] // a member leaves it
    public async Task WhoJoinsOrLeavesWithAWindowOpen_IsToldTheValuesChanged_AndPaysNothingAsync(bool joins)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync(Lands, buildings: SmithBuilding("smith-weapon"));
        await using var owner = await OwnerAsync(server, "Muda", ct);
        await using var other = await ArriveAsync(server, "Vai", ct);
        var guild = owner.Player.Player.GuildId!.Value;
        if (!joins) await SetMemberAsync(server, other, guild, true, ct);
        await BuildSmithAsync(server, ct);
        var smith = await SmithOfAsync(server, other, ct);
        var (sword, material) = await GivePiecesAsync(server, other);
        var offer = await OfferAsync(other, smith, sword, ct);
        offer.Cost.Should().Be(joins ? 10_000 : 9_000);

        await SetMemberAsync(server, other, guild, joins, ct);
        await other.Bot.SendAsync(new RefineRequest { Position = offer.Position, Type = offer.Type }, ct);
        await HearsAsync(other, Pt(Texts.Upgrade.ValuesChanged), ct);

        (other.Player.GetPoint(EPoint.GOLD), material.Count, sword.ItemId).Should().Be((Yang, (byte)2, TestServer.RefineSword));
        (await GuildGoldAsync(server, guild)).Should().Be(0);
    }

    [Fact]
    public async Task ASmithWhoMovedWithAWindowOpen_IsGoneForItAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync(Lands, buildings: WalledSmiths);
        await using var owner = await OwnerAsync(server, "Fugiu", ct);
        await AddBuildingAsync(server, Smith, 61_000, 60_800, ct);
        var smith = await SmithOfAsync(server, owner, ct);
        var (sword, material) = await GivePiecesAsync(server, owner);
        var offer = await OfferAsync(owner, smith, sword, ct);

        await AddBuildingAsync(server, Ring, 61_000, 61_000, ct);
        await SmithMovesAsync(server, owner, (smith.PositionX, smith.PositionY), ct);
        await owner.Bot.SendAsync(new RefineRequest { Position = offer.Position, Type = offer.Type }, ct);
        await HearsAsync(owner, Pt(Texts.Lands.SmithGone), ct);

        (owner.Player.GetPoint(EPoint.GOLD), material.Count, sword.ItemId).Should().Be((Yang, (byte)2, TestServer.RefineSword));
    }

    // the guild's terms stay with the guild's smith: the next window of a scroll, and a town smith of the same NPC number, have the town's
    [Fact]
    public async Task AScrollAndATownSmith_HaveTheTownsTerms_AlsoAfterAGuildSmithsWindowAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync(Lands, buildings: SmithBuilding("smith-weapon"));
        server.Services.GetRequiredService<RefineTables>().Scrolls = new Dictionary<uint, RefineScroll>
        {
            [TestServer.RefineStone] = new(RefineScrollKind.Stone, []),
        };
        await using var owner = await OwnerAsync(server, "Cidade", ct);
        await using var stranger = await ArriveAsync(server, "Fregues", ct);
        await BuildSmithAsync(server, ct);
        var smith = await SmithOfAsync(server, stranger, ct);
        var (sword, _) = await GivePiecesAsync(server, stranger);
        var stone = await server.GiveItemAsync(stranger.Player, TestServer.RefineStone);
        (await OfferAsync(stranger, smith, sword, ct)).Probability.Should().Be(70);

        await stranger.Bot.SendAsync(new ItemUseToItem
        {
            SourceWindow = stone.Window, SourcePosition = (ushort)stone.Position, TargetWindow = sword.Window,
            TargetPosition = (ushort)sword.Position,
        }, ct);
        var offer = await stranger.Bot.WaitForAsync<RefineInformation>(null, HeadlessClient.DefaultTimeout, ct);
        (offer.Cost, offer.Probability).Should().Be((10_000, 60), "a scroll is no smith");

        server.Services.GetRequiredService<RefineTables>().Blacksmiths.Add(SmithNpc);
        var town = server.SpawnMonster(SmithNpc, stranger.Player.PositionX + 100, stranger.Player.PositionY);
        await stranger.Bot.WaitForAsync<SpawnCharacter>(s => s.Vid == town.Vid, HeadlessClient.DefaultTimeout, ct);
        offer = await OfferAsync(stranger, town, sword, ct);
        (offer.Cost, offer.Probability).Should().Be((10_000, 60), "the same NPC in town");
        await stranger.Bot.SendAsync(new RefineRequest { Position = offer.Position, Type = offer.Type }, ct);
        await stranger.Bot.SyncAsync(ct);
        (await GuildGoldAsync(server, owner.Player.Player.GuildId!.Value)).Should().Be(0, "no share of a town's fee");
    }

    [Theory]
    [InlineData(false)] // the owner pulls the building down
    [InlineData(true)] // the plot is lost, no member entered the game
    public async Task TheSmithGoes_WithHisBuildingPulledDown_AndWithThePlotLostAsync(bool lost)
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new DayClock();
        await using var server = await StartAsync(Lands, buildings: SmithBuilding("smith-weapon"), clock: clock, options: o => o.GuildLand.IdleDays = 1);
        await using var visitor = await ArriveAsync(server, "Passante", ct);
        await using var owner = await ArriveAsync(server, "Dono", ct, guild: "Donos");
        await GivePlotAsync(server, owner, clock, ct);
        await AddBuildingAsync(server, Smith, 61_000, 61_000, ct);
        var smith = await SmithOfAsync(server, visitor, ct);

        if (lost)
        {
            await owner.DisposeAsync();
            await server.WaitForTheSessionToEndAsync("dono", ct);
            clock.Days(1);
            await PassAsync(server);
        }
        else
        {
            var building = (await SeesBuildingAsync(owner, Smith, ct)).Vid;
            await PullAsync(owner, building, ct);
            await HearsAsync(owner, Pt(Texts.Lands.PulledDown), ct);
            await owner.DisposeAsync();
        }

        await server.WaitOnTheTickAsync(() => visitor.Player.NearbyEntities.All(e => e.Vid != smith.Vid), "the smith is gone", ct);
        await server.OnTheTickAsync(() => visitor.Player.NearbyEntities.Should().NotContain(e => e is MonsterEntity && e.EntityClass == SmithNpc));
    }

    /// <summary>Once armed, the commit of the next delete of a building lands and is not answered, as a busy database may do</summary>
    /// <summary>The commit of the transaction that ran the armed command lands, and its answer does not come back</summary>
    private sealed class LostAnswer(string verb) : DbCommandInterceptor, IDbTransactionInterceptor
    {
        public int Arm;
        private DbContext? _delete;

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command, CommandEventData eventData,
            InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (command.CommandText.StartsWith(verb, StringComparison.Ordinal) && command.CommandText.Contains("GuildBuildings", StringComparison.Ordinal) &&
                Interlocked.Exchange(ref Arm, 0) == 1) _delete = eventData.Context;
            return new(result);
        }

        public Task TransactionCommittedAsync(DbTransaction transaction, TransactionEndEventData eventData, CancellationToken cancellationToken = default)
        {
            if (_delete is null || !ReferenceEquals(eventData.Context, _delete)) return Task.CompletedTask;
            _delete = null;
            throw new SqliteException("database is locked", 5);
        }
    }

    [Fact]
    public async Task APullDownWhoseAnswerWasLost_StillLeavesTheWorldAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var lost = new LostAnswer("DELETE");
        await using var server = await StartAsync(Lands, buildings: SmithBuilding("smith-weapon"), database: lost);
        await using var owner = await OwnerAsync(server, "Perdido", ct);
        await AddBuildingAsync(server, Smith, 61_000, 61_000, ct);
        var smith = await SmithOfAsync(server, owner, ct);
        var building = (await SeesBuildingAsync(owner, Smith, ct)).Vid;
        lost.Arm = 1;

        await PullAsync(owner, building, ct);

        await server.WaitOnTheTickAsync(() => owner.Player.NearbyEntities.All(e => e.Vid != building && e.Vid != smith.Vid), "both gone", ct);
        lost.Arm.Should().Be(0, "the delete was the one whose answer was lost");
        (await BuiltAsync(server)).Should().BeEmpty();
    }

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
            .Select(x => x.Amount).ToListAsync(ct)).Should().BeEquivalentTo([1_000L, 500L, 0L], "the third found the guild full");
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
