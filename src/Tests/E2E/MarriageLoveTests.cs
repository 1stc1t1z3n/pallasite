using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API.Game.Types.Combat;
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
public sealed class MarriageLoveTests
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
                new SpecialKind { Name = "feather", Items = [TestServer.FishingBook], Effect = "LoveFeather" },
                new SpecialKind { Name = "bracelet", Items = [TestServer.ExperienceRing], Effect = "LoversExperience" },
                new SpecialKind { Name = "necklace", Items = [TestServer.HalvingCharm], Effect = "LoversAttack" },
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

        // together: points, on both views and in the row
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

        // a wears the bracelet, b wears the feather
        await WearAsync(server, a, pa, TestServer.ExperienceRing, ct);
        await server.OnTheTickAsync(() => service.PointsOf(pa).Should().Be(60, "ten days, one a day"));
        await WearAsync(server, b, pb, TestServer.FishingBook, ct);
        await server.OnTheTickAsync(() => service.PointsOf(pa).Should().Be(70, "the partner's feather: two a day"));

        // engaged: the items give nothing
        await server.OnTheTickAsync(() => service.BonusOf(pa).Should().Be(default(LoverBonus)));
        int plain = 0;
        await server.OnTheTickAsync(() => plain = pa.ScaleExperience(1000));

        // married: the wearer and the partner beside him, at the step of 70 points
        await server.OnTheTickAsync(() => (pa.Marriage!.State, pb.Marriage!.State) = (MarriageState.Married, MarriageState.Married));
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

        // a divorce, as the tick sees it: nothing is left
        await server.OnTheTickAsync(() => pa.Marriage = null);
        await UntilOnTheTickAsync(server, () => pa.Lovers == default, "no pair, no items", ct);
    }
}
