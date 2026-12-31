using AwesomeAssertions;
using Game.Tests.Extensions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Combat;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Monsters;
using Pallasite.API.Game.Types.Players;
using Pallasite.API.Game.World;
using Pallasite.Extensions;
using Pallasite.Game.Drops;
using Pallasite.Game;
using Pallasite.Game.Extensions;
using Pallasite.Game.Services;
using Pallasite.Game.World.AI;
using Pallasite.Game.World.Entities;

namespace Game.Tests;

/// <summary>
/// Economy review of #73: the drop percentages (empty delta tables, the item rate overflow) and monster gold.
/// </summary>
[Collection(EconomyMeterCollection.Name)]
public sealed class EconomyDropsTests : IAsyncDisposable
{
    private const uint MOB = 101;
    private const uint GOLD = 1;

    private readonly ServiceProvider _services;
    private readonly IItemManager _items = Substitute.For<IItemManager>();
    private readonly IMonsterManager _monsters = Substitute.For<IMonsterManager>();
    private readonly IMap _map = Substitute.For<IMap>();
    private readonly List<PlayerEntity> _players = [];
    private uint _vid = 100;

    /// <summary>
    /// The grades of the spirit stones come from the configuration: with a type the binder leaves empty, the death of every metin in the
    /// list threw instead of dropping its stone.
    /// </summary>
    [Fact]
    public void TheGradesOfTheSpiritStonesAreReadFromTheConfiguration()
    {
        using var services = new ServiceCollection().AddSingleton<IConfiguration>(new ConfigurationBuilder().AddPallasiteDefaults().Build()).AddGameOptions().BuildServiceProvider();
        var metin = services.GetRequiredService<IOptions<GameOptions>>().Value.Drops.MetinStones.Single(m => m.MonsterProtoId == 8005);
        metin.RankChance.ToArray().Should().Equal(30, 30, 30, 9, 1);
        DropProvider.StoneGrade(metin.RankChance, 100).Should().Be(4);
    }

    public EconomyDropsTests()
    {
        System.Text.Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance); // DropProvider's static reader needs EUC-KR, whatever test runs first
        var experience = Substitute.For<IExperienceManager, ILoadable>();
        experience.GetNeededExperience(Arg.Any<byte>()).Returns(1000u);
        experience.MaxLevel.Returns((byte)100);

        _services = new ServiceCollection()
            .AddCoreServices(new ConfigurationBuilder().Build())
            .AddGameServices()
            .AddSingleton(Substitute.For<IServerBase>())
            .AddPallasiteTestLogger()
            .UseInMemoryCache()
            .AddSingleton(Substitute.For<IHostEnvironment>())
            .AddSingleton<IConfiguration>(_ => new ConfigurationBuilder()
                .AddPallasiteDefaults()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    { "Database:Provider", "sqlite" },
                    { "Database:ConnectionString", "Data Source=economy_drops.db" },
                })
                .Build())
            .Replace(new ServiceDescriptor(typeof(IExperienceManager), _ => experience, ServiceLifetime.Singleton))
            .Replace(new ServiceDescriptor(typeof(IFileProvider), _ => Substitute.For<IFileProvider>(),
                ServiceLifetime.Singleton))
            .BuildServiceProvider();

        _items.GetItem(Arg.Any<uint>()).Returns(call => new ItemData { Id = call.Arg<uint>() });
        _items.CreateItem(Arg.Any<ItemData>(), Arg.Any<byte>())
            .Returns(call => new ItemInstance { ItemId = call.Arg<ItemData>().Id, Count = call.Arg<byte>() });
        _map.World.GenerateVid().Returns(_ => _vid++);
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var player in _players) player.Dispose();
        await _services.DisposeDrainedAsync();
    }

    /// <summary>Drop tables of a fresh <see cref="GameOptions"/>: nothing configured</summary>
    private DropProvider Drops(Random? dice = null) => new(NullLogger<DropProvider>.Instance,
        Options.Create(new GameOptions()), _items, Substitute.For<IParserService>(), Substitute.For<IFileProvider>(),
        dice ?? FixedRandom.Highest);

    private PlayerEntity Player(byte level)
    {
        var player = ActivatorUtilities.CreateInstance<PlayerEntity>(_services,
            new PlayerData { Id = 1, Name = "Hunter", Level = level, Empire = EEmpire.CHUNJO },
            Substitute.For<IGameConnection>());
        _players.Add(player);
        return player;
    }

    private MonsterEntity Monster(IDropProvider drops, byte level, EMonsterLevel rank, uint minGold = 0,
        uint maxGold = 0, EEntityType type = EEntityType.MONSTER)
    {
        _monsters.GetMonster(MOB).Returns(new MonsterData
        {
            Id = MOB, Type = type, Level = level, Rank = (byte)rank, Hp = 100, Experience = 1,
            MinGold = minGold, MaxGold = maxGold,
        });
        return new MonsterEntity(_monsters, drops, Substitute.For<IAnimationManager>(), _services, _map,
            NullLogger.Instance, MOB, 1000, 1000);
    }

    // Point 1: without configured tables (GameOptions as new) every kill threw ArgumentOutOfRangeException
    // (index -1). Point 2: GetMobItemRate was 100_000_000, which overflowed the int (100 -> 14_100_654).
    // The original adds 1000 (1 in 50000) or 500 (1 in 10000) at random: the highest dice never hit those.
    [Theory]
    [InlineData(1, 1, EMonsterLevel.PAWN, 100)] // same level: index 15
    [InlineData(10, 1, EMonsterLevel.PAWN, 70)] // 9 levels below: index 6
    [InlineData(10, 1, EMonsterLevel.KING, 60)] // a boss uses the boss table
    [InlineData(1, 40, EMonsterLevel.PAWN, 180)] // clamped to index 30
    [InlineData(40, 1, EMonsterLevel.PAWN, 1)] // clamped to index 0
    public void DropPercentages_WithoutConfiguredTables_AreTheOriginal(byte playerLevel, byte mobLevel,
        EMonsterLevel rank, int expected)
    {
        var drops = Drops(FixedRandom.Highest);
        var mob = Monster(drops, mobLevel, rank);

        var (delta, range, _) = drops.CalculateDropPercentages(Player(playerLevel), mob);

        delta.Should().Be(expected);
        range.Should().Be(4_000_000);
    }

    [Fact]
    public void ItemRate_IsAPercentage()
    {
        Player(1).GetMobItemRate().Should().Be(100);
    }

    // Point 2: a large rate (or rate x bonuses x premium) saturates instead of wrapping to a negative chance
    [Fact]
    public void DropPercentages_HugeRate_SaturatesInsteadOfOverflowing()
    {
        var drops = Drops();
        var mob = Monster(drops, 1, EMonsterLevel.PAWN);
        var player = Substitute.For<IPlayerEntity>();
        player.GetPoint(EPoint.LEVEL).Returns(1u);
        player.GetMobItemRate().Returns(int.MaxValue);
        player.GetPoint(EPoint.MALL_ITEM_BONUS).Returns(100u);
        player.GetPremiumRemainSeconds(EPremiumType.ITEM).Returns(60);

        drops.CalculateDropPercentages(player, mob).deltaPercentage.Should().Be(DropProvider.MaxDelta);
    }

    /// <summary>The rank is read from the points the client shows (a tenth of the alignment): +1, +2, +3, +5 for the four positive ranks, nothing else</summary>
    [Theory]
    [InlineData(0, 0)]
    [InlineData(9_990, 0)] // neutral, 999 shown
    [InlineData(10_000, 1)] // 1000 shown: the first positive rank
    [InlineData(39_990, 1)]
    [InlineData(40_000, 2)]
    [InlineData(79_990, 2)]
    [InlineData(80_000, 3)]
    [InlineData(119_990, 3)]
    [InlineData(120_000, 5)]
    [InlineData(200_000, 5)]
    [InlineData(-1, 0)]
    [InlineData(-45_000, 0)] // negative ranks: nothing
    [InlineData(-200_000, 0)]
    public void TheRankBonus_IsOnePercentPerPositiveStep(int alignment, int percent) =>
        AlignmentRules.DropBonusPercent(alignment).Should().Be(percent);

    /// <summary>The rank joins the mall bonus (both are percentages of the same chance, added together), before the server rate; off, it changes nothing</summary>
    [Theory]
    [InlineData(120_000, 0, true, 105)]
    [InlineData(120_000, 0, false, 100)]
    [InlineData(120_000, 20, true, 125)] // 20 + 5, not 20 then 5 on the result
    [InlineData(-45_000, 0, true, 100)]
    public void TheRankBonus_JoinsTheMallBonus_AndTheSettingTurnsItOff(int alignment, uint mall, bool on, int expected)
    {
        var drops = new DropProvider(NullLogger<DropProvider>.Instance,
            Options.Create(new GameOptions { Drops = new DropOptions { RankBonus = on } }), _items, Substitute.For<IParserService>(),
            Substitute.For<IFileProvider>(), FixedRandom.Highest);
        var mob = Monster(drops, 1, EMonsterLevel.PAWN);
        var player = Substitute.For<IPlayerEntity>();
        player.GetPoint(EPoint.LEVEL).Returns(1u);
        player.GetMobItemRate().Returns(100);
        player.GetPoint(EPoint.MALL_ITEM_BONUS).Returns(mall);
        player.Alignment.Returns(alignment);

        drops.CalculateDropPercentages(player, mob).deltaPercentage.Should().Be(expected);
    }

    /// <summary>The chance of the items is doubled once, whatever gives it: the gloves (the effect DropChance of the worn kind), a bought status, or both</summary>
    [Theory]
    [InlineData(false, false, 100)]
    [InlineData(true, false, 200)]
    [InlineData(false, true, 200)]
    [InlineData(true, true, 200)] // both: still once
    public void TheDoubleDropChance_IsOnce_WhateverGivesIt(bool gloves, bool status, int expected)
    {
        var drops = Drops(FixedRandom.Highest);
        var mob = Monster(drops, 1, EMonsterLevel.PAWN);
        var player = Substitute.For<IPlayerEntity, IHasSpecialGains>();
        player.GetPoint(EPoint.LEVEL).Returns(1u);
        player.GetMobItemRate().Returns(100);
        player.GetPremiumRemainSeconds(EPremiumType.ITEM).Returns(status ? 60 : 0);
        ((IHasSpecialGains)player).SpecialGains.Returns(gloves ? default(SpecialGains).With(SpecialItemEffect.DropChance, 0) : default);

        var result = drops.CalculateDropPercentages(player, mob);
        result.deltaPercentage.Should().Be(expected);
        result.dropRange.Should().Be(4_000_000, "the range of the roll does not change: the gloves double the chance only");
    }

    /// <summary>The classic gloves on someone who also bought the status: the chance is doubled once, not four times</summary>
    [Fact]
    public void TheClassicGloves_WithABoughtStatus_DoubleOnce()
    {
        var drops = Drops(FixedRandom.Highest);
        var mob = Monster(drops, 1, EMonsterLevel.PAWN);
        var player = Substitute.For<IPlayerEntity, IHasSpecialGains>();
        player.GetPoint(EPoint.LEVEL).Returns(1u);
        player.GetMobItemRate().Returns(100);
        player.GetPremiumRemainSeconds(EPremiumType.ITEM).Returns(60);
        var gloves = new SpecialItemsOptions().Find(72004)!.Value;
        ((IHasSpecialGains)player).SpecialGains.Returns(default(SpecialGains).With(gloves.Effect, gloves.Percent));

        drops.CalculateDropPercentages(player, mob).deltaPercentage.Should().Be(200);
    }

    /// <summary>
    /// The doubled delta reaches each list the same way: the monster's own list, the common drops and the special material (the chance times 2), the list with a kill counter
    /// (twice on its single roll) and the stones of a Metin (times 2); the list with a minimum player level has a fixed chance and does not read the delta
    /// </summary>
    [Theory]
    [InlineData(1.67)]
    [InlineData(10)]
    [InlineData(50)]
    public void TheDoubledDelta_DoublesEveryListThatReadsIt(double chance)
    {
        DropProvider.TableChance(chance, 200).Should().BeInRange(2 * DropProvider.TableChance(chance, 100), 2 * DropProvider.TableChance(chance, 100) + 1, "common, own list and special material");
        DropProvider.KillGroupChance(40, 200).Should().Be(2 * DropProvider.KillGroupChance(40, 100), "the kill counter list: its single roll");
        DropProvider.MetinChance((int)chance, 200).Should().Be(2 * DropProvider.MetinChance((int)chance, 100), "the stones of a Metin");
    }

    /// <summary>The lucky coin doubles the CHANCE of yang, up to 100 %, and once with a bought status too</summary>
    [Theory]
    [InlineData(EMonsterLevel.PAWN, false, false, 20)]
    [InlineData(EMonsterLevel.PAWN, true, false, 40)]
    [InlineData(EMonsterLevel.PAWN, true, true, 40)] // the coin and the status: once
    [InlineData(EMonsterLevel.BOSS, true, false, 100)] // 50 doubled
    [InlineData(EMonsterLevel.KING, true, false, 100)] // never above 100
    public void TheLuckyCoin_DoublesTheYangChance_UpTo100(EMonsterLevel rank, bool coin, bool status, int expected)
    {
        var drops = Drops();
        var mob = Monster(drops, 1, rank, maxGold: 10);
        var player = Substitute.For<IPlayerEntity, IHasSpecialGains>();
        player.GetPoint(EPoint.LEVEL).Returns(1u);
        player.GetPremiumRemainSeconds(EPremiumType.GOLD).Returns(status ? 60 : 0);
        ((IHasSpecialGains)player).SpecialGains.Returns(coin ? default(SpecialGains).With(SpecialItemEffect.YangChance, 0) : default);

        drops.GoldDropPercent(player, mob).Should().Be(expected);
    }

    // Point 1: the startup check of the configuration
    [Theory]
    [InlineData(0, true)] // none: the original tables
    [InlineData(31, true)]
    [InlineData(3, false)]
    public void DeltaTables_AreCheckedAtStartup(int entries, bool valid)
    {
        var settings = Enumerable.Range(0, entries)
            .ToDictionary(i => $"Game:Drops:Delta:Normal:{i}", i => (string?)(i + 1).ToString());
        using var services = new ServiceCollection()
            .AddCoreServices(new ConfigurationBuilder().Build())
            .AddGameServices()
            .AddSingleton<IConfiguration>(new ConfigurationBuilder()
                .AddPallasiteDefaults()
                .AddInMemoryCollection(settings)
                .Build())
            .BuildServiceProvider();

        var read = () => services.GetRequiredService<IOptions<GameOptions>>().Value;

        if (valid)
        {
            // a configured table replaces the original one (not appended to it)
            read().Drops.Delta.NormalOrOriginal.Should().HaveCount(31).And
                .StartWith(entries == 0 ? DeltaChances.OriginalNormal.Take(1) : [1u]);
        }
        else
        {
            read.Should().Throw<OptionsValidationException>();
        }
    }

    // Point 3: monster gold, like the original's gold reward. A king of the player's level always drops (100%) and,
    // not being a metin, bursts into 25-35 piles without an owner: 25 with the lowest dice, 35 with the highest.
    [Theory]
    [InlineData(false, 35)]
    [InlineData(true, 25)]
    public void KillingAKing_DropsGoldPilesWithoutAnOwner(bool lowestDice, int expectedPiles)
    {
        var player = Player(1);
        var dice = lowestDice ? FixedRandom.Lowest : FixedRandom.Highest;
        var mob = Monster(Drops(dice), 1, EMonsterLevel.KING, minGold: 100, maxGold: 100);

        mob.Damage(player, EDamageType.NORMAL, 100);

        var piles = _map.ReceivedCalls()
            .Where(c => c.GetMethodInfo().Name == nameof(IMap.AddGroundItem))
            .Select(c => c.GetArguments())
            .Where(a => ((ItemInstance)a[0]!).ItemId == GOLD)
            .ToList();
        piles.Count.Should().Be(expectedPiles);
        piles.Should().AllSatisfy(a =>
        {
            ((uint)a[3]!).Should().BePositive();
            a[4].Should().BeNull("monster gold has no owner, like the original");
        });
    }

    [Fact]
    public void MonsterWithoutGold_DropsNoGold()
    {
        var mob = Monster(Drops(), 1, EMonsterLevel.KING);

        Drops().CalculateGoldDrops(Player(1), mob).Should().BeEmpty();
    }

    [Theory]
    [InlineData(EMonsterLevel.PAWN, 1, false, 0u, 20)]
    [InlineData(EMonsterLevel.KNIGHT, 1, false, 0u, 25)]
    [InlineData(EMonsterLevel.S_KNIGHT, 1, false, 0u, 30)]
    [InlineData(EMonsterLevel.BOSS, 1, false, 0u, 50)]
    [InlineData(EMonsterLevel.KING, 1, false, 0u, 100)]
    [InlineData(EMonsterLevel.PAWN, 1, true, 0u, 40)] // premium gold doubles it
    [InlineData(EMonsterLevel.PAWN, 1, false, 50u, 30)] // mall gold bonus +50%
    [InlineData(EMonsterLevel.KING, 1, true, 0u, 100)] // never above 100
    [InlineData(EMonsterLevel.PAWN, 10, false, 0u, 14)] // 9 levels above: 20 * 70%
    [InlineData(EMonsterLevel.BOSS, 10, false, 0u, 30)] // a boss uses the boss table: 50 * 60%
    public void GoldDropPercent_LikeTheOriginal(EMonsterLevel rank, byte playerLevel, bool premium,
        uint mallBonus, int expected)
    {
        var drops = Drops();
        var mob = Monster(drops, 1, rank, maxGold: 10);
        var player = Substitute.For<IPlayerEntity>();
        player.GetPoint(EPoint.LEVEL).Returns((uint)playerLevel);
        player.GetPoint(EPoint.MALL_GOLD_BONUS).Returns(mallBonus);
        player.GetPremiumRemainSeconds(EPremiumType.GOLD).Returns(premium ? 60 : 0);

        drops.GoldDropPercent(player, mob).Should().Be(expected);
    }

    // Drop groups of mob_drop_item.txt (kill, limit): loaded through the real parser

    private const string KillGroup = "Group\tKill\n{\n\tMob\t101\n\tType\tkill\n\tkill_drop\t1\n\t1\t10\t1\t20\t0\n\t2\t11\t2\t25\t0\n}\n";

    private async Task<DropProvider> LoadedAsync(string mobDropItem, Random dice, string? commonDrops = null, RatesOptions? rates = null)
    {
        System.Text.Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance);
        var dir = Directory.CreateTempSubdirectory("qc-drops-").FullName;
        var path = Path.Combine(dir, "mob_drop_item.txt");
        await File.WriteAllTextAsync(path, mobDropItem, TestContext.Current.CancellationToken);
        var files = Substitute.For<IFileProvider>();
        if (commonDrops is not null)
        {
            var common = Path.Combine(dir, "common_drop_item.txt");
            await File.WriteAllTextAsync(common, commonDrops, TestContext.Current.CancellationToken);
            files.GetFileInfo("common_drop_item.txt").Returns(
                new Microsoft.Extensions.FileProviders.Physical.PhysicalFileInfo(new FileInfo(common)));
        }

        files.GetFileInfo("mob_drop_item.txt").Returns(
            new Microsoft.Extensions.FileProviders.Physical.PhysicalFileInfo(new FileInfo(path)));
        var drops = new DropProvider(NullLogger<DropProvider>.Instance, Options.Create(new GameOptions { Rates = rates ?? new RatesOptions() }), _items,
            new ParserService(Substitute.For<Microsoft.Extensions.Logging.ILoggerFactory>(), files), files, dice);
        await drops.LoadAsync(TestContext.Current.CancellationToken);
        return drops;
    }

    // A kill group is picked by weight: the lowest draw is the first item, the highest the last. It used to answer an
    // index counted from the end of the list (out of it), so the kill threw.
    [Theory]
    [InlineData(true, 10u, 1)]
    [InlineData(false, 11u, 2)]
    public async Task KillGroup_DropsTheItemTheDrawPicks(bool lowestDice, uint item, byte count)
    {
        var dice = lowestDice ? FixedRandom.Lowest : FixedRandom.Highest;
        var drops = await LoadedAsync(KillGroup, dice);
        var mob = Monster(drops, 1, EMonsterLevel.PAWN);

        var items = drops.CalculateMobDropItemGroupItems(Player(1), mob, 100, 4_000_000);

        var dropped = items.Should().ContainSingle().Which;
        dropped.ItemId.Should().Be(item);
        dropped.Count.Should().Be(count);
    }

    // The original skips a kill group of "no kills" (kill_drop 0); here it stopped the whole load
    [Fact]
    public async Task KillGroup_WithZeroKillDrop_IsSkipped_AndTheRestLoads()
    {
        var drops = await LoadedAsync(KillGroup.Replace("kill_drop\t1", "kill_drop\t0").Replace("Mob\t101", "Mob\t102") +
                                      KillGroup, FixedRandom.Lowest);

        drops.GetMonsterDropsForMob(102).Should().BeNull();
        drops.GetMonsterDropsForMob(101).Should().NotBeNull();
    }

    // The limit group belongs to its monster: it used to drop from any monster for a player of that level
    [Theory]
    [InlineData(101u, 25, 1)] // its monster, the level is enough
    [InlineData(101u, 19, 0)] // its monster, too low
    [InlineData(999u, 25, 0)] // another monster
    public async Task LimitGroup_DropsOnlyFromItsMonster(uint groupMob, byte playerLevel, int expected)
    {
        var drops = await LoadedAsync(
            $"Group\tLimit\n{{\n\tMob\t{groupMob}\n\tType\tlimit\n\tLevel_limit\t20\n\t1\t10\t1\t1\n}}\n",
            FixedRandom.Lowest);
        var mob = Monster(drops, 1, EMonsterLevel.PAWN);

        drops.CalculateLevelDropItems(Player(playerLevel), mob, 100, 4_000_000).Length.Should().Be(expected);
    }

    /// <summary>The list with a minimum player level has a fixed chance: the doubled chance of the gloves (a delta of twice) does not change what it gives</summary>
    [Theory]
    [InlineData(100, 700_000, 0)] // the chance is 60 %: a roll above it, no drop
    [InlineData(200, 700_000, 0)] // twice the delta: still none (doubled it would be 120 %)
    [InlineData(200, 400_000, 1)] // the roll is below it: drops at either delta
    [InlineData(100, 400_000, 1)]
    public async Task TheMinimumLevelList_IgnoresTheDoubledChance(int delta, int roll, int expected)
    {
        var drops = await LoadedAsync("Group\tLimit\n{\n\tMob\t101\n\tType\tlimit\n\tLevel_limit\t20\n\t1\t10\t1\t60\n}\n",
            new FixedRandom((min, max) => max == DropProvider.LevelDropRange + 1 ? roll : min));
        var mob = Monster(drops, 1, EMonsterLevel.PAWN);

        drops.CalculateLevelDropItems(Player(25), mob, delta, 4_000_000).Length.Should().Be(expected);
    }

    // An item number 1 in a table is yang: the ground item carries the amount of the table, and the meter counts it as yang
    [Fact]
    public void KillDropping_AnItemOne_IsYangWithItsAmount()
    {
        var drops = Substitute.For<IDropProvider>();
        drops.CalculateDropPercentages(Arg.Any<IPlayerEntity>(), Arg.Any<MonsterEntity>()).Returns((100, 100, 100));
        drops.TableYangAmount(Arg.Any<uint>()).Returns(call => call.Arg<uint>() * 3); // the server's yang rate (x3 here)
        System.Collections.Immutable.ImmutableArray<ItemInstance> none = [];
        drops.CalculateCommonDropItems(Arg.Any<IPlayerEntity>(), Arg.Any<MonsterEntity>(), Arg.Any<int>(), Arg.Any<int>(), Arg.Any<int>()).Returns(none);
        drops.CalculateDropItemGroupItems(Arg.Any<MonsterEntity>(), Arg.Any<int>(), Arg.Any<int>(), Arg.Any<int>()).Returns(none);
        drops.CalculateMobDropItemGroupItems(Arg.Any<IPlayerEntity>(), Arg.Any<MonsterEntity>(), Arg.Any<int>(), Arg.Any<int>()).Returns(none);
        drops.CalculateLevelDropItems(Arg.Any<IPlayerEntity>(), Arg.Any<MonsterEntity>(), Arg.Any<int>(), Arg.Any<int>()).Returns(none);
        drops.CalculateEtcDropItems(Arg.Any<MonsterEntity>(), Arg.Any<int>(), Arg.Any<int>(), Arg.Any<int>())
            .Returns([new ItemInstance { ItemId = 1, Count = 7 }]);
        var player = Player(1);
        var mob = Monster(drops, 1, EMonsterLevel.PAWN);
        var before = (EconomyMeter.Total(true, true, MoveReason.MobDrop), EconomyMeter.Total(false, true, MoveReason.MobDrop));

        mob.Damage(player, EDamageType.NORMAL, 100);

        var ground = _map.ReceivedCalls().Where(c => c.GetMethodInfo().Name == nameof(IMap.AddGroundItem))
            .Select(c => c.GetArguments()).Single(a => ((ItemInstance)a[0]!).ItemId == 1);
        ((uint)ground[3]!).Should().Be(21, "the amount of the drop (7) after the yang rate (x3), not 1");
        ground[4].Should().BeNull("yang has no owner");
        (EconomyMeter.Total(true, true, MoveReason.MobDrop) - before.Item1).Should().BeGreaterThanOrEqualTo(21);
        (EconomyMeter.Total(false, true, MoveReason.MobDrop) - before.Item2).Should().Be(0, "it is not an item");
    }

    // A failing drop must not leave the death half done: the monster is dead and the killer has the experience
    [Fact]
    public void Kill_WhenTheDropsThrow_TheMonsterStillDies()
    {
        var drops = Substitute.For<IDropProvider>();
        drops.CalculateDropPercentages(Arg.Any<IPlayerEntity>(), Arg.Any<MonsterEntity>())
            .Returns(_ => throw new InvalidOperationException("broken drop"));
        var player = Player(1);
        var mob = Monster(drops, 1, EMonsterLevel.PAWN);

        var kill = () => mob.Damage(player, EDamageType.NORMAL, 100);

        kill.Should().NotThrow();
        mob.Dead.Should().BeTrue();
        player.GetPoint(EPoint.EXPERIENCE).Should().BePositive();
    }

    // A line of common_drop_item.txt has a section per rank (pawn, super pawn, knight, super knight): a monster
    // drops from its own rank's, and a boss or a king from none. Every section used to apply to every monster.
    private const string CommonDrops =
        "A\t1\t100\t400\t11\t1\tB\t1\t100\t400\t12\t1\tC\t1\t100\t400\t13\t1\tD\t1\t100\t400\t14\t1";

    [Theory]
    [InlineData(EMonsterLevel.PAWN, 11u)]
    [InlineData(EMonsterLevel.S_PAWN, 12u)]
    [InlineData(EMonsterLevel.KNIGHT, 13u)]
    [InlineData(EMonsterLevel.S_KNIGHT, 14u)]
    [InlineData(EMonsterLevel.BOSS, 0u)]
    [InlineData(EMonsterLevel.KING, 0u)]
    public async Task CommonDrops_AreOfTheMonstersRank(EMonsterLevel rank, uint expected)
    {
        var drops = await LoadedAsync("", FixedRandom.Lowest, CommonDrops);
        var mob = Monster(drops, 1, rank);

        var items = drops.CalculateCommonDropItems(Player(5), mob, 100, 100, 4_000_000);

        items.Select(x => x.ItemId).Should().Equal(expected == 0 ? [] : [expected]);
    }

    // A repeated drop group adds its items to the first (they were lost), a repeated limit group is ignored
    [Fact]
    public async Task RepeatedGroups_DropJoins_LimitKeepsTheFirst()
    {
        const string Drop = "Group\tDrop\n{{\n\tMob\t101\n\tType\tdrop\n\t1\t{0}\t1\t1\n}}\n";
        const string Limit = "Group\tLimit\n{{\n\tMob\t101\n\tType\tlimit\n\tLevel_limit\t5\n\t1\t{0}\t1\t1\n}}\n";
        var drops = await LoadedAsync(string.Format(Drop, 10) + string.Format(Drop, 11) + string.Format(Limit, 20) +
                                      string.Format(Limit, 21), FixedRandom.Lowest);

        drops.GetDropItemsGroupForMob(101)!.Drops.Select(x => x.ItemProtoId).Should().Equal(10u, 11u);
        drops.LevelDrops.Should().ContainSingle().Which.Drops.Single().ItemProtoId.Should().Be(20u);
    }

    // A metin draws one group a stage and spawns it 1, 1, 2, 2, 2, 2, 3, 3, 3, 3 times: it used to spawn every group
    [Fact]
    public void Metin_SpawnsOneGroupAStage_WithTheStagesCount()
    {
        var world = Substitute.For<IWorld>();
        foreach (var id in new uint[] { 1, 2 })
        {
            world.GetGroup(id).Returns(new SpawnGroup { Id = id, Leader = 101, Members = [new SpawnMember { Id = 101 }] });
        }

        var drops = Drops();
        var stone = Monster(drops, 1, EMonsterLevel.PAWN);
        stone.Map = _map;
        stone.Proto.AttackSpeed = 1;
        stone.Proto.MoveSpeed = 2;
        var behaviour = new StoneBehaviour(world, _monsters, drops, Substitute.For<IAnimationManager>(),
            NullLogger<StoneBehaviour>.Instance, _services);
        behaviour.Init(stone);
        var attacker = Player(1);
        int Spawned() => world.ReceivedCalls().Count(c => c.GetMethodInfo().Name == nameof(IWorld.SpawnEntity));

        stone.Health = 95; // the first tenth lost
        behaviour.TookDamage(attacker, 5);
        Spawned().Should().Be(2, "one group of two monsters, once");

        stone.Health = 5; // the tenth stage at once: three times
        behaviour.TookDamage(attacker, 90);
        Spawned().Should().Be(2 + 6);
    }

    /// <summary>A stone of 1000 with one group of two monsters, made whole at <paramref name="percent"/> of its life AFTER the behaviour began (a dungeon grows it then)</summary>
    private (MonsterEntity Stone, StoneBehaviour Behaviour, Func<int> Spawned, PlayerEntity Attacker) GrownStone(long percent)
    {
        var world = Substitute.For<IWorld>();
        foreach (var id in new uint[] { 1, 2 })
        {
            world.GetGroup(id).Returns(new SpawnGroup { Id = id, Leader = 101, Members = [new SpawnMember { Id = 101 }] });
        }

        var drops = Drops();
        var stone = Monster(drops, 1, EMonsterLevel.PAWN);
        stone.Map = _map;
        stone.Proto.Hp = 1000;
        stone.Proto.AttackSpeed = 1;
        stone.Proto.MoveSpeed = 2;
        var behaviour = new StoneBehaviour(world, _monsters, drops, Substitute.For<IAnimationManager>(), NullLogger<StoneBehaviour>.Instance, _services);
        behaviour.Init(stone);
        stone.GrowLife(percent);
        return (stone, behaviour, () => world.ReceivedCalls().Count(c => c.GetMethodInfo().Name == nameof(IWorld.SpawnEntity)) / 2, Player(1));
    }

    // S2-112, cases 1, 2 and 8 (docs/design/dungeons/instances.md): the ten steps are tenths of the life the stone really has, 22 groups in all
    [Theory]
    [InlineData(100, 100)] // 1 member (and 0 %: 3 members)
    [InlineData(220, 220)] // 3 members at 60 %: life 2200
    public void AStonesCalls_AreTenthsOfItsRealLife_WhateverItGrewTo(long percent, int tenth)
    {
        var (stone, behaviour, spawned, attacker) = GrownStone(percent);
        stone.MaxHealth.Should().Be(1000 * percent / 100);

        var groups = 0;
        for (var step = 1; step <= 10; step++)
        {
            stone.Health = (10 - step + 1) * tenth - 1; // one under the number of the step
            behaviour.TookDamage(attacker, 1);
            groups += StoneBehaviour.SpawnsForStage(step);
            spawned().Should().Be(groups, $"step {step}");
        }

        groups.Should().Be(22);
    }

    // S2-112, cases 3 to 6: the edge of a step, a hit past several, a step called once, a hit that kills
    [Fact]
    public void AGrownStone_CallsAtTheEdge_OncePerStep_AndNothingWhenTheHitKills()
    {
        var (stone, behaviour, spawned, attacker) = GrownStone(220);

        stone.Health = 1980; // the edge of step 2 (below 1980): step 1 only
        behaviour.TookDamage(attacker, 1);
        spawned().Should().Be(1);
        stone.Health = 1979; // step 2
        behaviour.TookDamage(attacker, 1);
        spawned().Should().Be(2);

        stone.Health = 1000; // one hit past several: one call, that of the last step it reached (below 1100: step 6)
        behaviour.TookDamage(attacker, 979);
        spawned().Should().Be(2 + StoneBehaviour.SpawnsForStage(6));

        var before = spawned();
        stone.Health = 1500; // the life goes back up and down again: no second call of a step that was called
        behaviour.TookDamage(attacker, 1);
        stone.Health = 1099;
        behaviour.TookDamage(attacker, 1);
        spawned().Should().Be(before, "step 6 was called");

        stone.Health = 0; // the hit that kills calls nothing
        behaviour.TookDamage(attacker, 1099);
        spawned().Should().Be(before);
    }

    // ---- BAL-01: the server rates of items and yang (docs/design/items/drop-rates.md)

    private DropProvider DropsWith(RatesOptions rates, Random? dice = null) => new(NullLogger<DropProvider>.Instance,
        Options.Create(new GameOptions { Rates = rates }), _items, Substitute.For<IParserService>(),
        Substitute.For<IFileProvider>(), dice ?? FixedRandom.Highest);

    [Fact]
    public void TheRates_AreX1_WithoutConfiguration()
    {
        var rates = new RatesOptions();
        (rates.Item, rates.GoldDrop, rates.GoldAmount).Should().Be((100, 100, 100));
        rates.IsValid.Should().BeTrue();
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(50, 50)]
    [InlineData(100, 100)]
    [InlineData(250, 250)]
    [InlineData(1000, 1000)]
    public void ItemRate_MultipliesTheChanceOfEveryItemDrop(int rate, int expected)
    {
        var drops = DropsWith(new RatesOptions { Item = rate });
        var mob = Monster(drops, 1, EMonsterLevel.PAWN);

        drops.CalculateDropPercentages(Player(1), mob).deltaPercentage.Should().Be(expected); // 100 at x1: same level
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(100, 20)]
    [InlineData(250, 50)]
    [InlineData(1000, 200)] // not capped at 100: the roll is 1-100, so it always drops
    public void GoldDropRate_MultipliesTheChanceOfYang(int rate, int expected)
    {
        var drops = DropsWith(new RatesOptions { GoldDrop = rate });
        var mob = Monster(drops, 1, EMonsterLevel.PAWN, maxGold: 10);
        var player = Substitute.For<IPlayerEntity>();
        player.GetPoint(EPoint.LEVEL).Returns(1u);

        drops.GoldDropPercent(player, mob).Should().Be(expected);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(100, 100)]
    [InlineData(250, 250)]
    [InlineData(50, 50)]
    public void GoldAmountRate_MultipliesEachPileOfYang(int rate, int pile)
    {
        var drops = DropsWith(new RatesOptions { GoldAmount = rate });
        var mob = Monster(drops, 1, EMonsterLevel.KING, minGold: 3500, maxGold: 3500); // a boss: 100 % to drop, 35 piles of 100
        var player = Substitute.For<IPlayerEntity>();
        player.GetPoint(EPoint.LEVEL).Returns(1u);

        var piles = drops.CalculateGoldDrops(player, mob);

        piles.Select(x => (int)x.Amount).Where(x => x > 0).Should().OnlyContain(x => x == pile);
        piles.Sum(x => (long)x.Amount).Should().Be(pile * 35L);
    }

    [Fact]
    public void TheRatesOfItemsAndYang_AreIndependentOfEachOther()
    {
        var drops = DropsWith(new RatesOptions { Item = 300, GoldDrop = 100, GoldAmount = 100 });
        var mob = Monster(drops, 1, EMonsterLevel.PAWN, maxGold: 10);
        var player = Substitute.For<IPlayerEntity>();
        player.GetPoint(EPoint.LEVEL).Returns(1u);
        player.GetMobItemRate().Returns(100);

        drops.CalculateDropPercentages(player, mob).deltaPercentage.Should().Be(300);
        drops.GoldDropPercent(player, mob).Should().Be(20);
    }

    // Yang that comes from an item table: the amount follows the yang rate, the chance does not follow the item rate too
    // (or "items x2, yang x2" would give x4 chances); a table with both rates set
    private const string YangAndItemGroup = "Group\tDrop\n{\n\tMob\t101\n\tType\tdrop\n\t1\t1\t10\t0.5\n\t2\t11\t1\t0.5\n}\n";

    [Fact]
    public async Task TableYang_FollowsTheYangRateInItsAmount_AndNotTheItemRateInItsChance()
    {
        var rates = new RatesOptions { Item = 200, GoldAmount = 300 };
        var drops = await LoadedAsync(YangAndItemGroup, FixedRandom.Highest, rates: rates);
        var mob = Monster(drops, 1, EMonsterLevel.PAWN);
        // chance 0.5 (5000 of a range of 10000): the highest dice needs the rate of the items for an item, and the yang stays out of it
        var (delta, _, yangDelta) = drops.CalculateDropPercentages(Player(1), mob);
        delta.Should().Be(200, "the kill's chance with the item rate");
        yangDelta.Should().Be(100, "and without it, next to it");

        var items = drops.CalculateDropItemGroupItems(mob, delta, yangDelta, 10_000);

        items.Select(x => x.ItemId).Should().Equal(11u);
        drops.TableYangAmount(10).Should().Be(30, "10 yang from the table at x3");
        DropProvider.TableDelta(1, delta, yangDelta).Should().Be(100, "the chance of the yang is the kill's without the item rate");
        DropProvider.TableDelta(11, delta, yangDelta).Should().Be(200, "an item keeps it");
    }

    // A yang rate of 0 makes no ground item (and no meter line), and a table's yang is cut at what a character can hold
    [Fact]
    public void KillDropping_AnItemOne_WithAYangRateOfZero_MakesNothingOnTheGround()
    {
        var drops = Substitute.For<IDropProvider>();
        drops.CalculateDropPercentages(Arg.Any<IPlayerEntity>(), Arg.Any<MonsterEntity>()).Returns((100, 100, 100));
        drops.TableYangAmount(Arg.Any<uint>()).Returns(0u);
        System.Collections.Immutable.ImmutableArray<ItemInstance> none = [];
        drops.CalculateCommonDropItems(Arg.Any<IPlayerEntity>(), Arg.Any<MonsterEntity>(), Arg.Any<int>(), Arg.Any<int>(), Arg.Any<int>()).Returns(none);
        drops.CalculateDropItemGroupItems(Arg.Any<MonsterEntity>(), Arg.Any<int>(), Arg.Any<int>(), Arg.Any<int>()).Returns(none);
        drops.CalculateMobDropItemGroupItems(Arg.Any<IPlayerEntity>(), Arg.Any<MonsterEntity>(), Arg.Any<int>(), Arg.Any<int>()).Returns(none);
        drops.CalculateLevelDropItems(Arg.Any<IPlayerEntity>(), Arg.Any<MonsterEntity>(), Arg.Any<int>(), Arg.Any<int>()).Returns(none);
        drops.CalculateEtcDropItems(Arg.Any<MonsterEntity>(), Arg.Any<int>(), Arg.Any<int>(), Arg.Any<int>())
            .Returns([new ItemInstance { ItemId = 1, Count = 7 }]);
        var mob = Monster(drops, 1, EMonsterLevel.PAWN);

        mob.Damage(Player(1), EDamageType.NORMAL, 100);

        _map.ReceivedCalls().Where(c => c.GetMethodInfo().Name == nameof(IMap.AddGroundItem))
            .Select(c => c.GetArguments()).Where(a => ((ItemInstance)a[0]!).ItemId == 1).Should().BeEmpty();
    }

    [Fact]
    public void TableYang_IsCutAtWhatACharacterCanHold()
    {
        var drops = DropsWith(new RatesOptions { GoldAmount = 100_000 });

        drops.TableYangAmount(uint.MaxValue).Should().Be(1_999_999_999u);
        drops.TableYangAmount(2_000_000u).Should().Be(1_999_999_999u, "x1000 of a big amount passes it: cut");
        drops.TableYangAmount(255).Should().Be(255_000u);
    }

    [Theory]
    [InlineData(100, 100, 7u, 100)]
    [InlineData(100, 250, 17u, 100)]
    [InlineData(300, 100, 7u, 100)]
    [InlineData(0, 100, 7u, 100)]
    [InlineData(100, 0, 0u, 100)]
    [InlineData(400, 1000, 70u, 100)]
    public void TheTableYang_RatesAreIndependent(int item, int yang, uint amount, int deltaOfYang)
    {
        var drops = DropsWith(new RatesOptions { Item = item, GoldAmount = yang });

        drops.TableYangAmount(7).Should().Be(amount);
        var (delta, _, yangDelta) = drops.CalculateDropPercentages(Player(1), Monster(drops, 1, EMonsterLevel.PAWN));
        delta.Should().Be(DropProvider.Delta(100, item));
        DropProvider.TableDelta(1, delta, yangDelta).Should().Be(deltaOfYang, "the yang of a table is out of the rate of the items, also at 0 (no item drops)");
    }

    [Theory]
    [InlineData(-1, 100, 100, false)]
    [InlineData(100_001, 100, 100, false)]
    [InlineData(100, -5, 100, false)]
    [InlineData(100, 100, 100_001, false)]
    [InlineData(0, 0, 0, true)]
    [InlineData(100_000, 100_000, 100_000, true)]
    public void TheRates_AreCheckedAtStart(int item, int goldDrop, int goldAmount, bool valid) =>
        new RatesOptions { Item = item, GoldDrop = goldDrop, GoldAmount = goldAmount }.IsValid.Should().Be(valid);

    // For any rate the chance is the x1 chance times the rate, cut down; more rate never gives less; nothing wraps around
    private static readonly int[] FixedRates = [0, 1, 33, 100, 101, 250, 999, 100_000];

#pragma warning disable CA5394 // seeded, for a reproducible property test
    [Fact]
    public void Property_TheRateScalesTheChance_MonotonicallyAndWithoutOverflow()
    {
        var random = new Random(7);
        var last = -1;
        foreach (var rate in FixedRates.Concat(Enumerable.Range(0, 200).Select(_ => random.Next(0, 100_001))).OrderBy(x => x))
        {
            var drops = DropsWith(new RatesOptions { Item = rate });
            var delta = drops.CalculateDropPercentages(Player(1), Monster(drops, 1, EMonsterLevel.PAWN)).deltaPercentage;
            delta.Should().Be((int)(100L * rate / 100));
            delta.Should().BeGreaterThanOrEqualTo(last);
            last = delta;
        }
    }

    // The four forms of the tables (common and group `chance * delta / 100`, kill `40000 * delta / kills`, etc `multiplier * delta
    // / 100`, metin `chance * delta * 400`) go through one function: never negative, never lower with a bigger delta, and
    // never wrapped, at the largest delta the rate allows
    private static readonly int[] Deltas = [0, 1, 100, 100_000, 10_000_000, DropProvider.MaxDelta];

    [Theory]
    [InlineData(0.04, 0.01)]    // common and group: chance, / 100
    [InlineData(6666.0, 1.0)]   // kill: 40000 / kills
    [InlineData(1.5, 0.01)]     // etc: multiplier / 100
    [InlineData(100.0, 400.0)]  // metin: chance * 400
    [InlineData(4_000_000.0, 400.0)]
    public void TheChanceOfATable_NeverWrapsOrFalls_AtTheHighestRate(double chance, double factor)
    {
        var last = 0;
        foreach (var delta in Deltas)
        {
            var percent = DropProvider.Chance(chance, delta, factor);
            percent.Should().BeGreaterThanOrEqualTo(last, "delta {0}", delta);
            last = percent;
        }

        DropProvider.Chance(chance, int.MaxValue, factor).Should().BeGreaterThanOrEqualTo(last);
    }

    [Fact]
    public void AtTheHighestItemRate_TheDeltaStaysWhereEveryRollPasses()
    {
        var drops = DropsWith(new RatesOptions { Item = RatesOptions.MaxRate });
        var mob = Monster(drops, 1, EMonsterLevel.KING);
        var player = Player(1);

        var (delta, range, _) = drops.CalculateDropPercentages(player, mob);

        delta.Should().BePositive().And.BeLessThanOrEqualTo(DropProvider.MaxDelta);
        DropProvider.Chance(1, delta, 1.0 / 100 * 100).Should().BeGreaterThanOrEqualTo(Math.Min(delta, range));
    }

    // One place for the chance at a level (DropChances): the number a row says is the one the kill draws against, for a player 10 levels
    // below, equal and 10 above, with the table of the bosses or the other (a metin has the other, whatever its rank)
    [Theory]
    [InlineData(EEntityType.MONSTER, EMonsterLevel.PAWN, 150, 100, 50)]
    [InlineData(EEntityType.MONSTER, EMonsterLevel.BOSS, 150, 100, 30)]
    [InlineData(EEntityType.STONE, EMonsterLevel.KING, 150, 100, 50)]
    public void TheChanceOfARow_IsTheOneTheKillDrawsAgainst(EEntityType type, EMonsterLevel rank, int below, int equal, int above)
    {
        var drops = Drops();
        var options = new GameOptions { Drops = { MetinStones = [new MetinStoneDrop((int)MOB, 60, [100])], SpiritStones = [28030] } };
        var data = new MonsterData { Id = MOB, Type = type, Level = 40, Rank = (byte)rank };
        var provider = Substitute.For<IDropProvider>();
        provider.GetDropItemsGroupForMob(MOB).Returns(new DropItemGroup { MonsterProtoId = MOB, Drops = [new() { ItemProtoId = 10, Amount = 1, Chance = 10 }] });
        provider.GetMonsterDropsForMob(MOB).Returns(new MonsterItemGroup { MonsterProtoId = MOB, MinKillCount = 100, Drops = [new() { ItemProtoId = 11, Amount = 1 }], Probabilities = [1] });
        provider.LevelDrops.Returns([new LevelItemGroup { MonsterProtoId = MOB, LevelLimit = 30, Drops = [new() { ItemProtoId = 12, Amount = 1, Chance = 10_000 }] }]);
        provider.EtcDrops.Returns([]);

        foreach (var (level, percent) in new[] { (30, below), (40, equal), (50, above) })
        {
            var (delta, range, _) = drops.CalculateDropPercentages(Player((byte)level), Monster(drops, 40, rank, type: type));
            delta.Should().Be(percent, "the kill's percentage, at the rate of x1");
            var rows = DropChances.Rows(provider, options, data, (uint)level).ToDictionary(r => r.Item);
            rows[10].Chance.Should().Be(Math.Round(DropProvider.TableChance(10, delta) / (double)range * 100, 6));
            rows[11].Chance.Should().Be(Math.Round(DropProvider.KillGroupChance(100, delta) / (double)range * 100, 6));
            rows[12].Chance.Should().Be(Math.Round(10_000 / (double)DropProvider.LevelDropRange * 100, 6)); // no level changes it
            rows[12].Rule.Should().Be("fromLevel");
            rows[12].MinLevel.Should().Be(30u);
            if (type == EEntityType.STONE) rows[28030].Chance.Should().Be(Math.Round(DropProvider.MetinChance(60, delta) / (double)range * 100, 6));
        }
    }

    // The numbers of the design: at the rate of x1 and a player 10 levels below / equal / above, a single drop of 10,000
    [Theory]
    [InlineData(EMonsterLevel.PAWN, 15_000, 10_000, 5_000)]
    [InlineData(EMonsterLevel.BOSS, 15_000, 10_000, 3_000)]
    public void TheChancesOfEachTable_AtThreeLevels(EMonsterLevel rank, int below, int equal, int above)
    {
        var boss = rank == EMonsterLevel.BOSS;
        foreach (var (player, expected) in new[] { (30u, below), (40u, equal), (50u, above) })
            DropProvider.TableChance(10_000, DropProvider.Delta(DropChances.LevelPercent(new DeltaChances(), player, 40, boss), 100)).Should().Be(expected);
    }

    // The kill keeps its draws: the two of the lucky kill, in this order, and none more for the level
    [Fact]
    public void TheKillsPercentage_DrawsTwiceAndInTheSameOrder()
    {
        var ranges = new List<(long, long)>();
        var drops = Drops(new FixedRandom((min, max) => { ranges.Add((min, max)); return max - 1; }));
        drops.CalculateDropPercentages(Player(40), Monster(drops, 40, EMonsterLevel.PAWN));
        ranges.Should().Equal((1, 50001), (1, 10001));
    }
}
