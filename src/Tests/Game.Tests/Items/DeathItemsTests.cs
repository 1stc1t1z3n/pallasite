using AwesomeAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using NSubstitute;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Combat;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Game.World;
using Pallasite.API.Packets;
using Pallasite.Game;
using Pallasite.Game.Extensions;
using Pallasite.Game.GuildWars;
using Pallasite.Game.Matches;
using Pallasite.Game.World;
using Pallasite.Game.World.Entities;
using Pallasite.Tests;
using Xunit;

namespace Game.Tests;

/// <summary>Which deaths take items, and how many (CG-04, docs/design/combat/pvp-modes.md). What is written is in ItemDropPersistenceTests.DeathItems</summary>
public sealed class DeathItemsTests
{
    private const uint Pebble = 1000, Guard = 12345;

    [Theory]
    [InlineData(0, 0, 0, 0, 0)]
    [InlineData(-1, 20, 5, 5, 1)]
    [InlineData(-3999, 20, 5, 5, 1)]
    [InlineData(-4000, 40, 10, 10, 2)]
    [InlineData(-7999, 40, 10, 10, 2)]
    [InlineData(-8000, 60, 20, 30, 3)]
    [InlineData(-11999, 60, 20, 30, 3)]
    [InlineData(-12000, 80, 40, 40, 4)]
    [InlineData(-20000, 80, 40, 40, 4)]
    public void TheBandOfEachRank_IsThePublicWikis(int points, double bag, int bagItems, double worn, int wornItems)
    {
        var band = new DeathItemsOptions().BandAt(points);

        if (points >= 0) band.Should().BeNull();
        else (band!.BagPercent, band.BagItems, band.WornPercent, band.WornItems).Should().Be((bag, bagItems, worn, wornItems));
    }

    /// <summary>From a real configuration: what is written replaces the four bands, in any order, and a chance may have decimals</summary>
    [Fact]
    public void BandsOfTheOperator_ReplaceTheWikis()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Items:Bands:0:AtOrBelow"] = "-8000", ["Items:Bands:0:BagPercent"] = "37.5", ["Items:Bands:0:BagItems"] = "6", ["Items:Bands:0:WornPercent"] = "9", ["Items:Bands:0:WornItems"] = "1",
            ["Items:Bands:1:AtOrBelow"] = "-1", ["Items:Bands:1:BagPercent"] = "12.5", ["Items:Bands:1:BagItems"] = "3", ["Items:Bands:1:WornPercent"] = "2", ["Items:Bands:1:WornItems"] = "1",
        }).Build();
        var options = new DeathOptions();
        configuration.Bind(options);

        options.Items.IsValid.Should().BeTrue();
        options.Items.BandAt(-7999)!.BagPercent.Should().Be(12.5);
        options.Items.BandAt(-20_000)!.BagPercent.Should().Be(37.5);
    }

    [Fact]
    public void TheOptions_AreCheckedAtTheStart()
    {
        new DeathItemsOptions().IsValid.Should().BeTrue();
        new DeathItemsOptions { MinLevel = 0 }.IsValid.Should().BeFalse();
        new DeathItemsOptions { GuardItems = [0] }.IsValid.Should().BeFalse();
        new DeathItemsOptions().GuardItemsInUse().Should().Equal(70049u);
        new DeathItemsOptions { GuardItems = [12345] }.GuardItemsInUse().Should().Equal(12345u);
        new DeathItemsOptions().GuardItemsInUse(classic: false).Should().BeEmpty("the switch is off and the list empty");
        new DeathItemsOptions { GuardItems = [12345] }.GuardItemsInUse(classic: false).Should().Equal(12345u);
        new DeathItemsOptions { Bands = [new(0, 20, 5, 5, 1)] }.IsValid.Should().BeFalse("a rank that is not negative loses nothing");
        new DeathItemsOptions { Bands = [new(-1, 101, 5, 5, 1)] }.IsValid.Should().BeFalse();
        new DeathItemsOptions { Bands = [new(-1, double.NaN, 5, 5, 1)] }.IsValid.Should().BeFalse();
        new DeathItemsOptions { Bands = [new(-1, 20, -1, 5, 1)] }.IsValid.Should().BeFalse();
    }

    private static IItemManager Protos()
    {
        var items = Substitute.For<IItemManager, ILoadable>();
        items.GetItem(Arg.Any<uint>()).Returns(c => new ItemData { Id = c.Arg<uint>(), Name = "Pebble", Size = 1 });
        items.GetItem(Guard).Returns(new ItemData { Id = Guard, Name = "Ring", Size = 1, Type = (byte)EItemType.UNIQUE, WearFlags = (uint)EWearFlags.UNIQUE });
        return items;
    }

    /// <summary>Two players and a monster; the first has ten items and the worst rank, and wins every roll</summary>
    private static async Task<(TickWorld World, PlayerEntity Victim, PlayerEntity Other)> StandAsync(Action<IServiceCollection>? configure = null, IReadOnlyDictionary<string, string?>? settings = null)
    {
        var world = new TickWorld(mobs: 1, players: 2, items: Protos(), firstPlayerId: 7, configure: configure, settings: settings);
        world.GiveRows();
        var victim = world.Players[0];
        victim.Player.Level = 50;
        victim.Player.Alignment = -200_000;
        for (var i = 0; i < 10; i++) (await victim.Inventory.PlaceItemAsync(new ItemInstance { ItemId = Pebble, Count = 1 })).Should().BeTrue();
        victim.RollInclusive = (min, max) => max == 10_000 ? 1 : min < 0 ? 0 : max;
        world.Tick(10);
        world.Connections[0].Packets = [];
        return (world, victim, world.Players[1]);
    }

    private static void Kill(PlayerEntity victim, IEntity killer)
    {
        victim.Damage(killer, EDamageType.NORMAL, 1_000_000);
        victim.Dead.Should().BeTrue();
    }

    private static int Lost(PlayerEntity victim) => 10 - victim.Inventory.Items.Count;

    [Fact]
    public async Task AMonster_OrAPlayerOfAnotherKingdom_TakesItemsAsync()
    {
        var (world, victim, _) = await StandAsync();
        using (world)
        {
            Kill(victim, world.Monsters[0]);
            Lost(victim).Should().Be(10);
        }

        (world, victim, var other) = await StandAsync();
        using (world)
        {
            other.Player.Level = 50;
            other.Empire = other.Player.Empire = victim.Empire == EEmpire.JINNO ? EEmpire.SHINSOO : EEmpire.JINNO;
            Kill(victim, other);
            Lost(victim).Should().Be(10);
        }
    }

    /// <summary>The mark lets anyone hit him; it does not protect what he carries, or a murderer would hit first to be safe</summary>
    [Fact]
    public async Task AMarkedPlayer_KilledByHisOwnKingdom_LosesByHisRankAsync()
    {
        var (world, victim, other) = await StandAsync(settings: new Dictionary<string, string?> { ["Game:Pvp:Modes"] = "true" });
        using var _w = world;
        other.Player.Level = 50;
        victim.Mark();
        victim.Marked.Should().BeTrue();

        Kill(victim, other);

        Lost(victim).Should().Be(10);
    }

    [Theory]
    [InlineData("level 49")]
    [InlineData("neutral rank")]
    [InlineData("nine under zero")] // 0 on the screen
    [InlineData("switched off")]
    [InlineData("the roll is lost")]
    [InlineData("no killer")]
    public async Task WhatTheRuleSpares_LosesNothingAsync(string why)
    {
        var (world, victim, _) = await StandAsync();
        using var _w = world;
        switch (why)
        {
            case "level 49": victim.Player.Level = 49; break;
            case "neutral rank": victim.Player.Alignment = 0; break;
            case "nine under zero": victim.Player.Alignment = -9; break;
            case "switched off": world.Get<IOptions<GameOptions>>().Value.Death.Items.Enabled = false; break;
            case "the roll is lost": victim.RollInclusive = (_, max) => max == 10_000 ? 8_001 : max; break; // 80 % is up to 8000
        }

        if (why == "no killer") victim.Die();
        else Kill(victim, world.Monsters[0]);

        victim.Dead.Should().BeTrue();
        Lost(victim).Should().Be(0);
    }

    [Fact]
    public async Task TheLastWinningRoll_AndTheLimitOfTheRank_AreKeptAsync()
    {
        var (world, victim, _) = await StandAsync();
        using var _w = world;
        victim.Player.Alignment = -10; // -1 on the screen: 20 %, up to 5
        victim.RollInclusive = (min, max) => max == 10_000 ? 2_000 : min < 0 ? 0 : max;

        Kill(victim, world.Monsters[0]);

        Lost(victim).Should().Be(5);
    }

    [Fact]
    public async Task ByThePartnerOfADuel_LosesNothingAsync()
    {
        var (world, victim, other) = await StandAsync();
        using var _w = world;
        var pvp = world.Get<PvpManager>();
        pvp.Request(victim, other);
        pvp.Request(other, victim);
        pvp.InDuel(victim, other).Should().BeTrue();

        Kill(victim, other);

        Lost(victim).Should().Be(0);
    }

    [Theory]
    [InlineData(true)] // the enemy guild
    [InlineData(false)] // a monster, while the guild is at war
    public async Task InAGuildWar_LosesNothingAsync(bool byThePlayer)
    {
        var wars = Substitute.For<IGuildWarRules>();
        wars.InWar(default!).ReturnsForAnyArgs(true);
        wars.Killed(default!, default!).ReturnsForAnyArgs(true);
        wars.AreEnemies(default!, default!).ReturnsForAnyArgs(true);
        wars.Restart(default!).ReturnsForAnyArgs(c => c.Arg<RestartRule>());
        var (world, victim, other) = await StandAsync(s => s.AddSingleton(wars));
        using var _w = world;

        Kill(victim, byThePlayer ? other : world.Monsters[0]);

        Lost(victim).Should().Be(0);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task InAnArenaMatch_LosesNothingAsync(bool byThePlayer)
    {
        var (world, victim, other) = await StandAsync();
        using var _w = world;
        var match = new Match(1, [victim.Player.Id], [other.Player.Id]) { State = MatchState.Round };
        world.Get<MatchRegistry>().Add(match).Should().BeTrue();

        Kill(victim, byThePlayer ? other : world.Monsters[0]);

        Lost(victim).Should().Be(0);
    }

    [Fact]
    public async Task TheGuardItem_Worn_IsTheOnlyOneThatFallsAsync()
    {
        var (world, victim, _) = await StandAsync();
        using var _w = world;
        world.Get<IOptions<GameOptions>>().Value.Death.Items.GuardItems = [Guard];
        var worn = new ItemInstance { ItemId = Guard, Count = 1, Id = Guid.NewGuid(), Window = WindowType.INVENTORY, Position = (uint)(victim.Inventory.Size + (int)EquipmentSlot.UNIQUE1) };
        victim.Inventory.EquipmentWindow.SetItem(worn, (ushort)worn.Position).Should().BeTrue();

        Kill(victim, world.Monsters[0]);

        Lost(victim).Should().Be(0);
        victim.Inventory.EquipmentWindow.GetItem(EquipmentSlot.UNIQUE1).Should().BeNull("it fell in place of the rest");
    }

    [Fact]
    public async Task TheRankBecomesNegative_HeIsWarnedOnce_AndNotWithTheRuleOffAsync()
    {
        var (world, player, _) = await StandAsync();
        using var _w = world;
        player.Player.Alignment = 0;
        int Warnings() => world.Connections[0].Packets!.OfType<ChatOutcoming>().Count(c => c.Message == Texts.Combat.RankNegative.Format(player.Language, 50));

        player.AddAlignment(-9);
        Warnings().Should().Be(0, "still 0 on the screen");
        player.AddAlignment(-20_000);
        player.AddAlignment(-20_000);
        Warnings().Should().Be(1);

        world.Get<IOptions<GameOptions>>().Value.Death.Items.Enabled = false;
        player.Player.Alignment = 0;
        player.AddAlignment(-20_000);
        Warnings().Should().Be(1);
    }
}
