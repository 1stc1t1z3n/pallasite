using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Pallasite.Game;
using Pallasite.API;
using Pallasite.API.Game.Types.Combat;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Game.Types.Skills;
using Pallasite.API.Game.Types.Players;
using Pallasite.API.Packets;
using Pallasite.Game.Extensions;
using Pallasite.Game.Marriages;
using Pallasite.Game.Persistence;
using Pallasite.Game.Persistence.Entities;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>CG-10, parts M5 and M6: the love points of a pair and the lovers' items (docs/design/marriage.md), with two bots</summary>
public sealed partial class MarriageLoveTests
{
    private const string OtherMap = "metin2_map_b1";
    private const uint WildDog = 101;

    private static TestServer Server(Action<GameOptions>? more = null) => new()
    {
        MoreMaps = [$"{OtherMap} 0 0 4 4"],
        GameSettings = o =>
        {
            o.Special.Kinds =
            [
                new SpecialKind { Name = "feather", Items = [TestServer.FishingBook, TestServer.TimedFeather], Effect = "LoveFeather" },
                new SpecialKind { Name = "bracelet", Items = [TestServer.ExperienceRing], Effect = "LoversExperience" },
                new SpecialKind { Name = "necklace", Items = [TestServer.HalvingCharm, TestServer.LoveAmulet], Effect = "LoversAttack" },
                new SpecialKind { Name = "harmony", Items = [TestServer.FasterRankRing], Effect = "LoversGuard" },
                new SpecialKind { Name = "earrings", Items = [TestServer.ExperienceMedal], Effect = "LoversCritical" },
            ];
            more?.Invoke(o);
        },
    };

    private static async Task RowAsync(TestServer server, PlayerEntity a, PlayerEntity b, MarriageState state, int daysAgo, CancellationToken ct)
    {
        await using var scope = server.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
        var row = Marriage.Engage(a.Player.Id, b.Player.Id, DateTime.UtcNow.AddDays(-daysAgo).AddHours(-1));
        row.State = state;
        db.Marriages.Add(row);
        await db.SaveChangesAsync(ct);
        var service = server.Services.GetRequiredService<MarriageService>();
        await server.OnTheTickAsync(() => service.EnterAsync(a));
        await server.OnTheTickAsync(() => service.EnterAsync(b));
        await TestServer.WaitUntilAsync(() => Task.FromResult(a.Marriage is not null && b.Marriage is not null), "both read the pair", ct);
    }

    private static async Task<Marriage> SavedRowAsync(TestServer server, CancellationToken ct)
    {
        await using var scope = server.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<GameDbContext>().Marriages.AsNoTracking().SingleAsync(ct);
    }

    /// <summary>Puts a special item on through the client's own packet</summary>
    private static async Task WearAsync(TestServer server, HeadlessClient bot, PlayerEntity player, uint item, CancellationToken ct)
    {
        await server.GiveItemAsync(player, item);
        var bag = await bot.WaitForAsync<SetItem>(i => i.ItemId == item, HeadlessClient.DefaultTimeout, ct);
        await bot.SendAsync(new ItemUse { Window = bag.Window, Position = bag.Position }, ct);
        await bot.WaitForAsync<SetItem>(i => i.ItemId == item && i.Position != bag.Position, HeadlessClient.DefaultTimeout, ct);
    }

    private static async Task UntilOnTheTickAsync(TestServer server, Func<bool> check, string what, CancellationToken ct) =>
        await TestServer.WaitUntilAsync(async () =>
        {
            var ok = false;
            await server.OnTheTickAsync(() => ok = check());
            return ok;
        }, what, ct);

    [Fact]
    public async Task AKillOnThePartnersMap_AddsLovePoints_UpToTheDaysLimit_AndIsSavedAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = Server(o => o.Marriage.LoveFightPointsPerDay = 1);
        await server.InitializeAsync();
        var (a, _) = await server.EnterGameAsync("amor1", "Amor1", ct);
        await using var _a = a;
        var (b, _) = await server.EnterGameAsync("amor2", "Amor2", ct);
        await using var _b = b;
        var (pa, pb) = ((PlayerEntity)server.Player("Amor1"), (PlayerEntity)server.Player("Amor2"));
        await RowAsync(server, pa, pb, MarriageState.Married, 0, ct);
        var service = server.Services.GetRequiredService<MarriageService>();

        async Task KillOneAsync()
        {
            MonsterEntity monster = null!;
            await server.OnTheTickAsync(() => monster = server.SpawnMonster(WildDog, pa.PositionX + 100, pa.PositionY));
            await a.WaitForAsync<SpawnCharacter>(s => s.Vid == monster.Vid, HeadlessClient.DefaultTimeout, ct);
            await TestServer.KillAsync(a, pa, monster, ct);
        }

        // the partner on another map: the kill gives experience and no points
        var home = pb.Map;
        await server.OnTheTickAsync(() => pb.Map = server.World.GetMapByName(OtherMap));
        await KillOneAsync();
        await server.OnTheTickAsync(() => pa.Marriage!.FightUnits.Should().Be(0));
        await server.OnTheTickAsync(() => pb.Map = home);

        // beside him and in a fight of his own: points, on both views and in the row
        await server.OnTheTickAsync(() => pb.NoteMonsterFight());
        await KillOneAsync();
        long gained = 0;
        await server.OnTheTickAsync(() =>
        {
            gained = pa.Marriage!.FightUnits;
            gained.Should().BeInRange(1, MarriageRules.UnitsPerPoint);
            pb.Marriage!.FightUnits.Should().Be(gained);
        });
        await TestServer.WaitUntilAsync(async () => (await SavedRowAsync(server, ct)).FightUnits == gained, "the points are saved", ct);

        // the day is full: nothing more, however much is fought
        await server.OnTheTickAsync(() =>
        {
            service.Fought(pa, int.MaxValue, 1);
            service.Fought(pb, int.MaxValue, 1);
            pa.Marriage!.FightUnits.Should().Be(MarriageRules.UnitsPerPoint);
            service.PointsOf(pa).Should().Be(51);
        });
        await TestServer.WaitUntilAsync(async () => (await SavedRowAsync(server, ct)) is { FightUnits: MarriageRules.UnitsPerPoint, FightDayUnits: MarriageRules.UnitsPerPoint }, "the day's count is saved", ct);

        // and the count of the day is there after a new read of the row
        await server.OnTheTickAsync(() => service.EnterAsync(pa));
        await UntilOnTheTickAsync(server, () => pa.Marriage is { FightDayUnits: MarriageRules.UnitsPerPoint }, "read again", ct);
    }

    [Fact]
    public async Task WithSideBySideOn_FarAwayNoPointsNorItems_NearAndIdleNoPoints_NearAndFightingPointsAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = Server(o => (o.Marriage.LoveSideBySide, o.Marriage.LovePartnerActiveSeconds) = (true, 60));
        await server.InitializeAsync();
        var (a, _) = await server.EnterGameAsync("lado1", "Lado1", ct);
        await using var _a = a;
        var (b, _) = await server.EnterGameAsync("lado2", "Lado2", ct);
        await using var _b = b;
        var (pa, pb) = ((PlayerEntity)server.Player("Lado1"), (PlayerEntity)server.Player("Lado2"));
        await RowAsync(server, pa, pb, MarriageState.Married, 0, ct);
        await WearAsync(server, b, pb, TestServer.ExperienceRing, ct);
        var service = server.Services.GetRequiredService<MarriageService>();
        var (x, y) = await server.ReadAsync(() => (pb.PositionX, pb.PositionY));

        // far on the same map: no item of the partner and, though he fights, no points
        await server.OnTheTickAsync(() =>
        {
            pb.PlaceAt(x + PartyExperience.Range + 500, y);
            pb.NoteMonsterFight();
            service.Fought(pa, 1_000_000, 1);
            pa.Marriage!.FightUnits.Should().Be(0);
            service.BonusOf(pa).Experience.Should().Be(0);
        });

        // near and idle: the items serve, no points
        await server.OnTheTickAsync(() => pb.PlaceAt(x, y));
        var fresh = server.Services.GetRequiredService<IOptions<GameOptions>>().Value.Marriage;
        await server.OnTheTickAsync(() => fresh.LovePartnerActiveSeconds = 1);
        await Task.Delay(TimeSpan.FromSeconds(1.2), ct);
        await server.OnTheTickAsync(() =>
        {
            service.BonusOf(pa).Experience.Should().BePositive();
            service.Fought(pa, 1_000_000, 1);
            pa.Marriage!.FightUnits.Should().Be(0);
        });

        // near and fighting: his own hit on a monster counts
        MonsterEntity monster = null!;
        await server.OnTheTickAsync(() => monster = server.SpawnMonster(WildDog, pb.PositionX + 100, pb.PositionY));
        await server.OnTheTickAsync(() =>
        {
            monster.Damage(pb, EDamageType.NORMAL, 1);
            monster.RecordHit(pb);
            service.Fought(pa, 1_000_000, 1);
            pa.Marriage!.FightUnits.Should().BePositive();
        });
    }

    [Fact]
    public async Task ByDefault_TheSameMapIsEnough_FarAwayAndIdle_AndNoDailyLimitAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = Server();
        await server.InitializeAsync();
        var (a, _) = await server.EnterGameAsync("mapa1", "Mapa1", ct);
        await using var _a = a;
        var (b, _) = await server.EnterGameAsync("mapa2", "Mapa2", ct);
        await using var _b = b;
        var (pa, pb) = ((PlayerEntity)server.Player("Mapa1"), (PlayerEntity)server.Player("Mapa2"));
        await RowAsync(server, pa, pb, MarriageState.Married, 0, ct);
        await WearAsync(server, b, pb, TestServer.ExperienceRing, ct);
        var service = server.Services.GetRequiredService<MarriageService>();

        await server.OnTheTickAsync(() =>
        {
            pb.PlaceAt(pb.PositionX + PartyExperience.Range + 500, pb.PositionY);
            service.BonusOf(pa).Experience.Should().BePositive();
            service.Fought(pa, int.MaxValue, 1);
            pa.Marriage!.FightUnits.Should().BeGreaterThan(10 * MarriageRules.UnitsPerPoint, "one day can fill the cap");
        });
    }

    [Fact]
    public async Task APairReadWhileASaveIsStillQueued_IsReadAfterIt_AndAWarpLeavesTheRowSavedAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = Server();
        await server.InitializeAsync();
        var (a, _) = await server.EnterGameAsync("fila1", "Fila1", ct);
        await using var _a = a;
        var (b, _) = await server.EnterGameAsync("fila2", "Fila2", ct);
        await using var _b = b;
        var (pa, pb) = ((PlayerEntity)server.Player("Fila1"), (PlayerEntity)server.Player("Fila2"));
        await RowAsync(server, pa, pb, MarriageState.Married, 0, ct);
        var service = server.Services.GetRequiredService<MarriageService>();
        var rowId = pa.Marriage!.RowId;

        // the database is held for writing: what is queued cannot land, a read can
        async Task<IAsyncDisposable> HoldTheDatabaseAsync()
        {
            var scope = server.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
            await db.Database.BeginTransactionAsync(ct);
            await db.Marriages.Where(m => m.Id == rowId).ExecuteUpdateAsync(s => s.SetProperty(m => m.FightDay, m => m.FightDay), ct);
            return scope;
        }

        Task read = Task.CompletedTask;
        await using (await HoldTheDatabaseAsync())
        {
            await server.OnTheTickAsync(() =>
            {
                pa.WriteBehind!.SavePairPoints(rowId, 77, 1, 1);
                pa.Marriage = null;
                read = service.EnterAsync(pa);
            });
            await Task.Delay(TimeSpan.FromMilliseconds(500), ct);
        }

        await read.WaitAsync(HeadlessClient.DefaultTimeout, ct);
        await UntilOnTheTickAsync(server, () => pa.Marriage is not null, "read again", ct);
        await server.OnTheTickAsync(() => pa.Marriage!.FightUnits.Should().Be(77));

        // a warp (the way to another core): what was queued is committed before the client is sent on
        await using (await HoldTheDatabaseAsync())
        {
            await server.OnTheTickAsync(() =>
            {
                pa.WriteBehind!.SavePairPoints(rowId, 88, 1, 1);
                pa.Teleport(pa.PositionX + 500, pa.PositionY);
            });
            await Task.Delay(TimeSpan.FromMilliseconds(500), ct);
        }

        await a.WaitForAsync<Warp>(_ => true, HeadlessClient.DefaultTimeout, ct);
        (await SavedRowAsync(server, ct)).FightUnits.Should().Be(88);
    }

    [Fact]
    public async Task TheAmuletIsShownToAllInSightWhenPutOn_AndTheFeatherTimeHasItsIconAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = Server();
        await server.InitializeAsync();
        var (a, _) = await server.EnterGameAsync("pena1", "Pena1", ct);
        await using var _a = a;
        var (b, _) = await server.EnterGameAsync("pena2", "Pena2", ct);
        await using var _b = b;
        var (pa, pb) = ((PlayerEntity)server.Player("Pena1"), (PlayerEntity)server.Player("Pena2"));
        await RowAsync(server, pa, pb, MarriageState.Married, 10, ct);

        await WearAsync(server, a, pa, TestServer.LoveAmulet, ct);
        await a.WaitForAsync<SpecialEffect>(e => e.Effect == ESpecialEffect.LOVERS_AMULET && e.Vid == pa.Vid, HeadlessClient.DefaultTimeout, ct);
        await b.WaitForAsync<SpecialEffect>(e => e.Effect == ESpecialEffect.LOVERS_AMULET && e.Vid == pa.Vid, HeadlessClient.DefaultTimeout, ct);

        await server.GiveItemAsync(pb, TestServer.TimedFeather);
        var bag = await b.WaitForAsync<SetItem>(i => i.ItemId == TestServer.TimedFeather, HeadlessClient.DefaultTimeout, ct);
        await b.SendAsync(new ItemUse { Window = bag.Window, Position = bag.Position }, ct);
        var icon = await b.WaitForAsync<AffectAdd>(x => x.Type == 505, HeadlessClient.DefaultTimeout, ct);
        (icon.PointApplyOn, icon.ApplyValue).Should().Be(((byte)0, 0), "it only shows");
        icon.Duration.Should().BeInRange(29 * 60, 30 * 60);

        var worn = await b.WaitForAsync<SetItem>(i => i.ItemId == TestServer.TimedFeather && i.Position != bag.Position, HeadlessClient.DefaultTimeout, ct);
        await b.SendAsync(new ItemUse { Window = worn.Window, Position = worn.Position }, ct);
        await b.WaitForAsync<AffectRemove>(x => x.Type == 505, HeadlessClient.DefaultTimeout, ct);
    }

    [Fact]
    public async Task TheHeartSaysAStateOnce_AHiddenPartnerIsFar_AndADivorceIsSaidOnceAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = Server();
        await server.InitializeAsync();
        var (a, _) = await server.EnterGameAsync("coracao1", "Coracao1", ct);
        await using var _a = a;
        var (b, _) = await server.EnterGameAsync("coracao2", "Coracao2", ct);
        await using var _b = b;
        var (c, _) = await server.EnterGameAsync("coracao3", "Coracao3", ct);
        await using var _c = c;
        var (pa, pb, pc) = ((PlayerEntity)server.Player("Coracao1"), (PlayerEntity)server.Player("Coracao2"), (PlayerEntity)server.Player("Coracao3"));
        await RowAsync(server, pa, pb, MarriageState.Married, 10, ct);
        Task SaidAsync(string line) => a.WaitForAsync<ChatOutcoming>(m => m.Message == line, HeadlessClient.DefaultTimeout, ct);
        async Task SilentAsync(string line) => await FluentActions.Awaiting(() => a.WaitForAsync<ChatOutcoming>(m => m.Message == line, TimeSpan.FromSeconds(2.5), ct))
            .Should().ThrowAsync<Exception>("it was said already");

        await SaidAsync("lover_near");
        await SilentAsync("lover_near");

        // a quiet second allocates nothing, married with the partner in the game or not married
        await server.OnTheTickAsync(() =>
        {
            foreach (var player in new[] { pa, pc })
            {
                for (var i = 0; i < 100; i++)
                {
                    player.TellTheHeart();
                    player.TellTheFeather();
                }

                var before = GC.GetAllocatedBytesForCurrentThread();
                player.TellTheHeart();
                player.TellTheFeather();
                player.TellTheHeart();
                player.TellTheFeather();
                var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
                allocated.Should().Be(0, player.Name);
            }
        });

        await server.OnTheTickAsync(() => pb.AddAffect((uint)ESkill.STEALTH, EApplyType.NONE, 0, (uint)EAffectFlags.EUNHYUNG, 60, 0, evenIfZero: true));
        await SaidAsync("lover_far"); // in the game, as in the friends list, and never near
        await SilentAsync("lover_logout");
        await server.OnTheTickAsync(() => pb.RemoveAffects((uint)ESkill.STEALTH));
        await SaidAsync("lover_near");

        await server.OnTheTickAsync(() => pa.Marriage = null);
        await SaidAsync("lover_divorce");
        await SilentAsync("lover_divorce");
    }

    [Fact]
    public async Task TheLoversItems_ServeBothOnOneMap_OnlyWhenMarried_AndOnlyAgainstMonstersAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = Server(o => o.Marriage.Tiers.Critical = [100, 100, 100, 100]);
        await server.InitializeAsync();
        var (a, _) = await server.EnterGameAsync("par1", "Par1", ct);
        await using var _a = a;
        var (b, _) = await server.EnterGameAsync("par2", "Par2", ct);
        await using var _b = b;
        var (pa, pb) = ((PlayerEntity)server.Player("Par1"), (PlayerEntity)server.Player("Par2"));
        await RowAsync(server, pa, pb, MarriageState.Engaged, 10, ct);
        var service = server.Services.GetRequiredService<MarriageService>();

        // engaged: a lovers' item does not go on; the feather does
        await server.GiveItemAsync(pa, TestServer.ExperienceRing);
        var bag = await a.WaitForAsync<SetItem>(i => i.ItemId == TestServer.ExperienceRing, HeadlessClient.DefaultTimeout, ct);
        await a.SendAsync(new ItemUse { Window = bag.Window, Position = bag.Position }, ct);
        await a.WaitForAsync<ChatOutcoming>(m => m.Message == Texts.Marriage.OnlyMarried.Format(Language.Pt), HeadlessClient.DefaultTimeout, ct);
        await server.OnTheTickAsync(() => pa.Inventory.EquipmentWindow.Unique1.Should().BeNull());
        // b wears the feather
        await server.OnTheTickAsync(() => service.PointsOf(pa).Should().Be(60, "ten days, one a day"));
        await WearAsync(server, b, pb, TestServer.FishingBook, ct);
        await server.OnTheTickAsync(() => service.PointsOf(pa).Should().Be(70, "the partner's feather: two a day"));

        int plain = 0;
        await server.OnTheTickAsync(() => plain = pa.ScaleExperience(1000));

        // married: the wearer and the partner beside him, at the step of 70 points
        await server.OnTheTickAsync(() => (pa.Marriage!.State, pb.Marriage!.State) = (MarriageState.Married, MarriageState.Married));
        await a.SendAsync(new ItemUse { Window = bag.Window, Position = bag.Position }, ct);
        await a.WaitForAsync<SetItem>(i => i.ItemId == TestServer.ExperienceRing && i.Position != bag.Position, HeadlessClient.DefaultTimeout, ct);
        await UntilOnTheTickAsync(server, () => pa.Lovers.Experience == 12 && pb.Lovers.Experience == 12, "both have the bracelet", ct);
        await server.OnTheTickAsync(() => pa.ScaleExperience(1000).Should().Be(plain * 112 / 100));

        // the partner elsewhere: the wearer keeps it, the other does not
        var home = pb.Map;
        await server.OnTheTickAsync(() => pb.Map = server.World.GetMapByName(OtherMap));
        await UntilOnTheTickAsync(server, () => pb.Lovers.Experience == 0, "the partner lost it", ct);
        await server.OnTheTickAsync(() => pa.Lovers.Experience.Should().Be(12));
        await server.OnTheTickAsync(() => pb.Map = home);

        // attack, guard and critical, worn by b, serving a: against monsters only
        await WearAsync(server, b, pb, TestServer.HalvingCharm, ct);
        await UntilOnTheTickAsync(server, () => pa.Lovers.Attack == 25, "the necklace serves the partner", ct);
        MonsterEntity monster = null!;
        await server.OnTheTickAsync(() => monster = server.SpawnMonster(WildDog, pa.PositionX + 100, pa.PositionY));
        await server.OnTheTickAsync(() =>
        {
            var vsMonster = pa.CalculateAttackBonus(monster, 1000);
            var vsPlayer = pa.CalculateAttackBonus(pb, 1000);
            var with = pa.Lovers;
            var married = pa.Marriage;
            pa.Marriage = null;
            pa.RefreshLovers();
            (vsMonster - pa.CalculateAttackBonus(monster, 1000)).Should().BeGreaterThanOrEqualTo(with.Attack, "added before the percentages");
            pa.CalculateAttackBonus(pb, 1000).Should().Be(vsPlayer, "nothing against a player");
            pa.Marriage = married;
            pa.RefreshLovers();
        });

        // b takes the earrings in place of the feather: every hit of a on a monster is critical, none on a player
        await server.OnTheTickAsync(() => pb.OverrideSpecialGains(default(Pallasite.Game.SpecialGains)
            .With(Pallasite.Game.SpecialItemEffect.LoversCritical, 0).With(Pallasite.Game.SpecialItemEffect.LoversGuard, 0)));
        await UntilOnTheTickAsync(server, () => pa.Lovers is { Critical: 100, Guard: > 0 }, "critical and guard", ct);
        await server.OnTheTickAsync(() =>
        {
            monster.Damage(pa, EDamageType.NORMAL, 10).Should().Be(20, "critical against a monster");
            pa.Damage(monster, EDamageType.SPECIAL, 100).Should().Be(100 - pa.Lovers.Guard, "less damage from a monster");
        });

        // an item taken off stops at once, for both: nothing waits for the next second
        await server.OnTheTickAsync(() =>
        {
            pb.OverrideSpecialGains(default);
            pa.RefreshLovers();
            pb.RefreshLovers();
            pa.Lovers.Experience.Should().Be(10, "ten days, the feather gone");
            pa.RemoveItem(pa.Inventory.EquipmentWindow.Unique1!);
            (pa.Lovers.Experience, pb.Lovers.Experience).Should().Be((0, 0));
        });

        // a divorce, as the tick sees it: nothing is left
        await server.OnTheTickAsync(() => pa.Marriage = null);
        await UntilOnTheTickAsync(server, () => pa.Lovers == default, "no pair, no items", ct);
    }
}
