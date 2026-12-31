using AwesomeAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.Game.Persistence;
using NSubstitute;
using Pallasite.API;
using Pallasite.Game.GuildWars;
using Microsoft.Extensions.Options;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Combat;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Packets;
using Pallasite.Game;
using Pallasite.Game.Dungeons;
using Pallasite.Game.Extensions;
using Pallasite.Game.World;
using Pallasite.Game.World.Entities;
using Pallasite.Tests;
using Xunit;

namespace Game.Tests;

/// <summary>The experience a death by a monster takes (docs/design/characters/game-loop-and-balance.md, 2.5): the rule, what is spared, and what he is told</summary>
public sealed class DeathLossTests
{
    [Theory]
    [InlineData(1_000_000u, 900_000u, 100, 100, 40_000u)] // 4 % of what the level needs, at level 20
    [InlineData(1_000_000u, 20_000u, 100, 100, 20_000u)] // never more than he has: the level is not lost
    [InlineData(1_000_000u, 0u, 100, 100, 0u)]
    [InlineData(100_000_000u, 90_000_000u, 100, 100, 800_000u)] // the cap at the rate x1
    [InlineData(100_000_000u, 90_000_000u, 250, 100, 2_000_000u)] // the cap grows with the rate of the level
    [InlineData(1_000_000u, 900_000u, 100, 50, 20_000u)] // a dungeon that keeps half
    [InlineData(1_000_000u, 900_000u, 100, 0, 0u)] // a dungeon that keeps none
    public void WhatADeathTakes_IsAShareOfTheLevel_CappedByTheRate_AndNeverMoreThanHeHas(uint needed, uint current, int rate, int dungeon, uint expected) =>
        new DeathOptions().Lost(needed, current, rate, dungeon, level: 20).Should().Be(expected);

    /// <summary>The classic bands: 4 % from level 10, 3 % from 28, 2 % from 45, 1 % from 63 (the cap and the chance stay)</summary>
    [Theory]
    [InlineData(10, 40_000u)]
    [InlineData(27, 40_000u)]
    [InlineData(28, 30_000u)]
    [InlineData(44, 30_000u)]
    [InlineData(45, 20_000u)]
    [InlineData(62, 20_000u)]
    [InlineData(63, 10_000u)]
    [InlineData(99, 10_000u)]
    public void WhatADeathTakes_FollowsTheBandOfTheLevel(int level, uint expected) =>
        new DeathOptions().Lost(1_000_000, 900_000, 100, 100, level).Should().Be(expected);

    /// <summary>What an operator writes replaces the classic bands, it is not added to them (the configuration binder adds to a list that has items)</summary>
    [Fact]
    public void BandsOfTheOperator_ReplaceTheClassicOnes_FromARealConfiguration()
    {
        DeathOptions Read(params (string Key, string Value)[] rows)
        {
            var configuration = new Microsoft.Extensions.Configuration.ConfigurationBuilder()
                .AddInMemoryCollection(rows.ToDictionary(r => "Death:" + r.Key, r => (string?)r.Value)).Build();
            var options = new DeathOptions();
            configuration.GetSection("Death").Bind(options);
            return options;
        }

        var one = Read(("Bands:0:From", "10"), ("Bands:0:Percent", "7"));
        one.ShareAt(10).Should().Be(7, "the same From as a classic band: the operator's percent, not the default's");
        one.ShareAt(70).Should().Be(7, "no classic band is left over");
        one.ShareAt(9).Should().Be(0);

        var none = Read();
        (none.ShareAt(10), none.ShareAt(30), none.ShareAt(50), none.ShareAt(70)).Should().Be((4, 3, 2, 1), "nothing written: the classic bands");
        none.IsValid.Should().BeTrue();
    }

    [Fact]
    public void AFlatShare_StillOverridesTheBands() =>
        new DeathOptions { SharePercent = 5 }.Lost(1_000_000, 900_000, 100, 100, 70).Should().Be(50_000u);

    [Theory]
    [InlineData(3, 3, 10, 800_000L, true)]
    [InlineData(0, 3, 10, 800_000L, false)]
    [InlineData(3, 101, 10, 800_000L, false)]
    [InlineData(3, 3, 0, 800_000L, false)]
    [InlineData(3, 3, 251, 800_000L, false)]
    [InlineData(3, 3, 10, -1L, false)]
    public void TheOptions_AreCheckedAtTheStart(int oneIn, int share, int minLevel, long cap, bool valid) =>
        new DeathOptions { OneIn = oneIn, SharePercent = share, MinLevel = minLevel, CapBase = cap }.IsValid.Should().Be(valid);

    private sealed class FakeRules(int? percent) : ICopyRules
    {
        public int? DeathLossPercent => percent;
        public int ExperiencePercentOf(MonsterEntity monster) => 100;
        public bool NoDrops(MonsterEntity monster) => false;
        public void MonsterDied(MonsterEntity monster) { }
        public void PlayerDied(PlayerEntity player) { }
        public bool MayComeBack(PlayerEntity player) => true;
        public void Acted() { }
        public bool MayCall(int count) => true;
        public void Called(MonsterEntity monster) { }
    }

    private static async Task<(TickWorld World, PlayerEntity Player, MonsterEntity Mob, FakeConnectionLike Packets)> StandAsync(int level = 30, uint experience = 500_000)
    {
        var world = new TickWorld(mobs: 1, players: 1, firstPlayerId: 7);
        await ((Pallasite.API.ILoadable)world.Get<IExperienceManager>()).LoadAsync(TestContext.Current.CancellationToken);
        var options = world.Get<IOptions<GameOptions>>().Value;
        options.Restart.HereSeconds = 0;
        options.Death.OneIn = 1; // every death asks for the loss: the roll is not what these tests are about
        var player = world.Players[0];
        player.Player.Level = (byte)level;
        player.Player.Experience = experience;
        world.Tick(10);
        world.Connections[0].Packets = [];
        return (world, player, world.Monsters[0], new FakeConnectionLike(world.Connections[0]));
    }

    private sealed record FakeConnectionLike(FakeConnection Connection)
    {
        public IEnumerable<CharacterPointChange> Changes => Connection.Packets!.OfType<CharacterPointChange>().Where(p => p.Type == (byte)EPoint.EXPERIENCE);
        public bool Told(string start) => Connection.Packets!.OfType<ChatOutcoming>().Any(c => c.Message.StartsWith(start, StringComparison.Ordinal));
    }

    /// <summary>The row the character has before the logout, as the database has it after a login</summary>
    private static async Task RowAsync(TickWorld world, PlayerEntity player, CancellationToken ct)
    {
        await using var scope = world.Get<IServiceProvider>().CreateAsyncScope();
        var data = player.Player;
        scope.ServiceProvider.GetRequiredService<GameDbContext>().Players.Add(new Pallasite.Game.Persistence.Entities.Player
        {
            Id = data.Id, AccountId = data.AccountId, CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow, Empire = EEmpire.SHINSOO,
            PlayerClass = 0, SkillGroup = 0, PlayTime = 0, Level = data.Level, Experience = data.Experience, Gold = 0, St = 0, Ht = 0, Dx = 0, Iq = 0,
            PositionX = data.PositionX, PositionY = data.PositionY, Health = 100, Mana = 100, Stamina = 100, BodyPart = 0, HairPart = 0,
            Name = data.Name, GivenStatusPoints = 0, AvailableStatusPoints = 0, AvailableSkillPoints = 0,
        });
        await scope.ServiceProvider.GetRequiredService<GameDbContext>().SaveChangesAsync(ct);
    }

    private static void KillByMonster(TickWorld world, PlayerEntity player, MonsterEntity mob)
    {
        player.Damage(mob, EDamageType.NORMAL, 1_000_000);
        player.Dead.Should().BeTrue();
        world.Tick(11_000); // past the wait of a restart on the spot
    }

    [Fact]
    public async Task ARestartOnTheSpotAfterAMonster_TakesTheShare_AndTellsHimAsABookDoesAsync()
    {
        var (world, player, mob, seen) = await StandAsync();
        using var _w = world;
        var needed = player.GetPoint(EPoint.NEEDED_EXPERIENCE);
        KillByMonster(world, player, mob);

        player.Respawn(town: false);

        var lost = (uint)((long)needed * 3 / 100);
        player.GetPoint(EPoint.EXPERIENCE).Should().Be(500_000 - lost);
        var change = seen.Changes.Should().ContainSingle().Subject;
        (change.Vid, change.Value, change.Amount).Should().Be((player.Vid, 500_000 - (int)lost, -(int)lost));
        seen.Told("You lost").Should().BeTrue();
    }

    [Fact]
    public async Task TheExperienceOfTheLevel_NeverGoesBelowItsStartAsync()
    {
        var (world, player, mob, _) = await StandAsync(experience: 10);
        using var _w = world;
        KillByMonster(world, player, mob);

        player.Respawn(town: false);

        player.GetPoint(EPoint.EXPERIENCE).Should().Be(0);
        player.GetPoint(EPoint.LEVEL).Should().Be(30);
    }

    [Theory]
    [InlineData("town")]
    [InlineData("below the level")]
    [InlineData("switched off")]
    public async Task WhatTheRuleSpares_LosesNothingAsync(string case_)
    {
        var (world, player, mob, seen) = await StandAsync(level: case_ == "below the level" ? 9 : 30);
        using var _w = world;
        if (case_ == "switched off") world.Get<IOptions<GameOptions>>().Value.Death.Enabled = false;
        KillByMonster(world, player, mob);

        player.Respawn(town: case_ == "town");

        player.GetPoint(EPoint.EXPERIENCE).Should().Be(500_000);
        seen.Changes.Should().BeEmpty();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task KilledByAMonstersFire_LosesNothing_WhetherItIsStillThereOrNotAsync(bool gone)
    {
        var (world, player, mob, seen) = await StandAsync();
        using var _w = world;
        player.Health = 10;
        player.StartDamageOverTime(EDamageType.FIRE, mob, 100, 3, TimeSpan.FromSeconds(1)).Should().BeTrue();
        if (gone) ((Pallasite.Game.World.Map)mob.Map!).DespawnEntity(mob);
        for (var i = 0; i < 50; i++) world.ServerTick(100);
        player.Dead.Should().BeTrue("fire kills");
        world.Tick(11_000);

        player.Respawn(town: false);

        player.GetPoint(EPoint.EXPERIENCE).Should().Be(500_000);
        seen.Changes.Should().BeEmpty();
    }

    /// <summary>A war: nothing is lost, as the design says (a player's blow and a duel go through the same flag)</summary>
    [Fact]
    public async Task InAWar_EvenWhenAMonsterGivesTheLastBlow_LosesNothingAsync()
    {
        var wars = Substitute.For<IGuildWarRules>();
        wars.InWar(default!).ReturnsForAnyArgs(true);
        var world = new TickWorld(mobs: 1, players: 1, configure: s => s.AddSingleton(wars));
        using var _w = world;
        await ((Pallasite.API.ILoadable)world.Get<IExperienceManager>()).LoadAsync(TestContext.Current.CancellationToken);
        world.Get<IOptions<GameOptions>>().Value.Death.OneIn = 1;
        world.Get<IOptions<GameOptions>>().Value.Restart.HereSeconds = 0;
        var victim = world.Players[0];
        victim.Player.Level = 30;
        victim.Player.Experience = 500_000;
        world.Tick(10);

        victim.Damage(world.Monsters[0], EDamageType.NORMAL, 1_000_000);
        world.Tick(11_000);
        victim.Dead.Should().BeTrue();
        victim.Respawn(town: false);

        victim.GetPoint(EPoint.EXPERIENCE).Should().Be(500_000);
    }

    [Fact]
    public void TheHalvingItems_AreNoneByDefault_AndAZeroIsRefused()
    {
        new DeathOptions().HalfLossItems.Should().BeEmpty();
        new DeathOptions { HalfLossItems = [72001] }.IsValid.Should().BeTrue();
        new DeathOptions { HalfLossItems = [0] }.IsValid.Should().BeFalse();
    }

    /// <summary>The list decides: a worn item on it halves the loss, one that is not on it or not worn does not</summary>
    [Theory]
    [InlineData(72001u, 72001u, true)]
    [InlineData(72001u, 70051u, false)] // a worn item that is not on the list
    [InlineData(72001u, 0u, false)] // nothing worn
    public void TheHalvingItem_IsTheOneOnTheList_AndWorn(uint listed, uint worn, bool halves) =>
        new DeathOptions { HalfLossItems = [listed] }.Halves(vnum => vnum == worn).Should().Be(halves);

    [Fact]
    public void WithoutAList_TheGoddessTearHalves()
    {
        new DeathOptions().Halves(vnum => vnum == 70012).Should().BeTrue();
        new DeathOptions().Halves(vnum => vnum == 70049).Should().BeFalse();
        new DeathOptions { HalfLossItems = [72001] }.Halves(vnum => vnum == 70012).Should().BeFalse("a list replaces the classic one");
        new DeathOptions().Halves(_ => true, classic: false).Should().BeFalse("the switch is off and the list empty");
        new DeathOptions { HalfLossItems = [72001] }.Halves(vnum => vnum == 72001, classic: false).Should().BeTrue("a list counts either way");
    }

    /// <summary>The list is set and nothing is worn: the death takes the whole 3 % and tells it. (The unique slots do not exist in the equipment window yet, so no item can be worn there to halve it.)</summary>
    [Fact]
    public async Task AListedItemThatIsNotWorn_TakesTheWholeShare_AndTheTextAgreesAsync()
    {
        var (world, player, mob, seen) = await StandAsync();
        using var _w = world;
        world.Get<IOptions<GameOptions>>().Value.Death.HalfLossItems = [72001];
        var share = (uint)((long)player.GetPoint(EPoint.NEEDED_EXPERIENCE) * 3 / 100); // 3 % of what the level needs, at level 30
        KillByMonster(world, player, mob);

        player.Respawn(town: false);

        player.GetPoint(EPoint.EXPERIENCE).Should().Be(500_000 - share);
        seen.Changes.Should().ContainSingle().Subject.Amount.Should().Be(-(int)share);
    }

    /// <summary>The last level of the table (it has a cost, for the next level that does not exist): nothing is taken, nothing is said, and the effect is not used up</summary>
    [Fact]
    public async Task AtTheLastLevel_NothingIsTaken_NothingIsSaid_AndTheEffectIsKeptAsync()
    {
        var (world, player, mob, seen) = await StandAsync();
        using var _w = world;
        player.Player.Level = world.Get<IExperienceManager>().MaxLevel;
        player.AddAffect(PlayerEntity.NoDeathLossAffect, EApplyType.NONE, 0, 0, 3600, 0, evenIfZero: true);
        KillByMonster(world, player, mob);
        seen.Connection.Packets!.Clear();

        player.Respawn(town: false);

        player.Player.Experience.Should().Be(500_000, "it is the row that is saved: the point reads 0 at the last level");
        player.HasAffect(PlayerEntity.NoDeathLossAffect).Should().BeTrue();
        seen.Changes.Should().BeEmpty();
        seen.Told("You lost").Should().BeFalse();
        seen.Told("The death").Should().BeFalse();
        seen.Told("Your experience protection").Should().BeFalse();
    }

    /// <summary>Dead and moved without a restart: the ways a player goes by his own will (portals, teleporters, and the scrolls that go through the same questions) refuse a dead one</summary>
    [Fact]
    public async Task ADeadPlayer_IsRefusedByEveryWayOfTravellingAsync()
    {
        var (world, player, mob, _) = await StandAsync();
        using var _w = world;
        KillByMonster(world, player, mob);

        player.WhyNotTravel().Should().NotBeNull("dead: no way of going anywhere but the restart");
        player.TryTravel(player.PositionX + 100, player.PositionY).Should().BeFalse();
        player.Dead.Should().BeTrue();
    }

    /// <summary>A duel spares the loss only when the partner is in sight: a duel left open with someone elsewhere makes no hunt free</summary>
    [Theory]
    [InlineData(true, 500_000u)]
    [InlineData(false, 0u)] // 0: less than he had
    public async Task ADuel_SparesTheLossOnlyWithThePartnerInSightAsync(bool inSight, uint expected)
    {
        var world = new TickWorld(mobs: 1, players: 2, firstPlayerId: 7);
        using var _w = world;
        await ((Pallasite.API.ILoadable)world.Get<IExperienceManager>()).LoadAsync(TestContext.Current.CancellationToken);
        world.Get<IOptions<GameOptions>>().Value.Death.OneIn = 1;
        world.Get<IOptions<GameOptions>>().Value.Restart.HereSeconds = 0;
        var (victim, partner) = (world.Players[0], world.Players[1]);
        victim.Player.Level = 30;
        victim.Player.Experience = 500_000;
        world.Tick(10);
        var pvp = world.Get<PvpManager>();
        pvp.Request(victim, partner);
        pvp.Request(partner, victim);
        pvp.InDuel(victim, partner).Should().BeTrue();
        if (!inSight)
        {
            partner.PlaceAt(victim.PositionX + 2_000_000, victim.PositionY);
            world.Tick(10);
            victim.NearbyEntities.Should().NotContain(e => e == partner, "out of sight");
        }

        KillByMonster(world, victim, world.Monsters[0]);
        victim.Respawn(town: false);

        if (inSight) victim.GetPoint(EPoint.EXPERIENCE).Should().Be(expected);
        else victim.GetPoint(EPoint.EXPERIENCE).Should().BeLessThan(500_000);
    }

    [Fact]
    public async Task LeavingTheGameDead_TheEffectIsUsedUpBeforeTheSave_AndTheExperienceIsWholeAsync()
    {
        var (world, player, mob, _) = await StandAsync();
        using var _w = world;
        var ct = TestContext.Current.CancellationToken;
        player.AddAffect(PlayerEntity.NoDeathLossAffect, EApplyType.NONE, 0, 0, 3600, 0, evenIfZero: true);
        await RowAsync(world, player, ct);
        KillByMonster(world, player, mob);

        // the save of the logout: OnDespawnAsync alone, so that what the entity holds after it is what it wrote (the map's despawn comes later)
        await player.OnDespawnAsync();

        player.AffectsToSave().Should().NotContain(a => a.Type == PlayerEntity.NoDeathLossAffect, "used up by the loss it spared, before it was written");
        await using var scope = world.Get<IServiceProvider>().CreateAsyncScope();
        (await scope.ServiceProvider.GetRequiredService<GameDbContext>().Players.AsNoTracking()
            .SingleAsync(p => p.Id == player.Player.Id, ct)).Experience.Should().Be(500_000);
    }

    [Fact]
    public async Task LeavingTheGameDead_WithNoEffect_TheSaveHasTheLowerExperienceAsync()
    {
        var (world, player, mob, _) = await StandAsync();
        using var _w = world;
        var ct = TestContext.Current.CancellationToken;
        var lost = (uint)((long)player.GetPoint(EPoint.NEEDED_EXPERIENCE) * 3 / 100);
        await RowAsync(world, player, ct);
        KillByMonster(world, player, mob);

        await world.World.DespawnPlayerAsync(player);
        await world.Get<WriteBehindQueue>().FlushAsync();

        await using var scope = world.Get<IServiceProvider>().CreateAsyncScope();
        (await scope.ServiceProvider.GetRequiredService<GameDbContext>().Players.AsNoTracking()
            .SingleAsync(p => p.Id == player.Player.Id, ct)).Experience.Should().Be(500_000 - lost);
    }

    [Fact]
    public async Task TheEffectThatSparesIt_IsUsedUpOnlyWhenThereWouldHaveBeenALossAsync()
    {
        var (world, player, mob, seen) = await StandAsync();
        using var _w = world;
        player.AddAffect(PlayerEntity.NoDeathLossAffect, EApplyType.NONE, 0, 0, 3600, 0, evenIfZero: true);
        KillByMonster(world, player, mob);
        player.HasAffect(PlayerEntity.NoDeathLossAffect).Should().BeTrue("the death itself does not take it");

        player.Respawn(town: false);

        player.GetPoint(EPoint.EXPERIENCE).Should().Be(500_000);
        player.HasAffect(PlayerEntity.NoDeathLossAffect).Should().BeFalse("used up by the loss it spared");
        seen.Told("Your experience protection").Should().BeTrue();
    }

    [Fact]
    public async Task TheEffectThatSparesIt_StaysWhenNothingWouldHaveBeenLostAsync()
    {
        var (world, player, mob, _) = await StandAsync(level: 9);
        using var _w = world;
        player.AddAffect(PlayerEntity.NoDeathLossAffect, EApplyType.NONE, 0, 0, 3600, 0, evenIfZero: true);
        KillByMonster(world, player, mob);

        player.Respawn(town: false);

        player.HasAffect(PlayerEntity.NoDeathLossAffect).Should().BeTrue();
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(100, true)]
    public async Task ADungeonsFile_DecidesTheLoss_OrTheNormalRuleHoldsAsync(int percent, bool loses)
    {
        var (world, player, mob, _) = await StandAsync();
        using var _w = world;
        ((Map)player.Map!).Rules = new FakeRules(percent); // the map he stands on asks the rules of its copy; the base map does the same here
        KillByMonster(world, player, mob);

        player.Respawn(town: false);

        (player.GetPoint(EPoint.EXPERIENCE) < 500_000).Should().Be(loses);
    }

    [Fact]
    public void ADungeonFile_MayKeepAShareOfTheLoss_From0To100()
    {
        const string Good = """
            { "id": "cave", "map": "test_map", "deathLossPercent": 50,
              "entry": { "npc": 9000, "minLevel": 5, "maxLevel": 50, "minPlayers": 1, "maxPlayers": 4, "x": 500, "y": 500 },
              "exit": { "map": "test_map", "x": 600, "y": 600 }, "timeLimitSeconds": 600 }
            """;

        DungeonFile.Parse("cave.json", Good).DeathLossPercent.Should().Be(50);
        var parse = () => DungeonFile.Parse("cave.json", Good.Replace("50,", "101,"));
        parse.Should().Throw<FatalLoadException>().Which.Message.Should().Contain("deathLossPercent");
    }
}
